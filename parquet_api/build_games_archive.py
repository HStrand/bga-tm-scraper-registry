"""
Build one zip of every game log in the `games` blob container and write it straight to
the `archives` container. Nothing is kept on disk and memory use is bounded: the zip is
produced as a stream, cut into blocks, and each block is uploaded as soon as it is full.
The archive appears under its name only when the last block is committed, so a run that
dies leaves the previous archive untouched.

Entries keep the blob path (`<playerId>/game_<tableId>_<playerId>.json`) and the blob's
last-modified time.

Blob access: the environment variable GAMES_ARCHIVE_CONNECTION_STRING, or
archive_blob_config.json next to this file, either {"connection_string": "..."} or
{"account_url": "https://<account>.blob.core.windows.net", "games_sas": "...", "archives_sas": "..."}
(two container tokens: read + list on `games`, create + write on `archives`).

A full build reads every log again (about two hours for 314,000 games on one core of the
VM, 13 GB written), so a log replaced by a re-scrape is picked up without any bookkeeping.

Usage:
    python build_games_archive.py                    # tfmstats-game-logs-<utc date>.zip; the
                                                     # Registry API (game-logs-archive) links to
                                                     # the newest file of that name
    python build_games_archive.py --dest-blob test/sample.zip --limit 200
"""

import argparse
import base64
import collections
import io
import json
import os
import sys
import time
import zipfile
from concurrent.futures import ThreadPoolExecutor

HERE = os.path.dirname(os.path.abspath(__file__))
SOURCE_CONTAINER = "games"
DEST_CONTAINER = "archives"


def log(msg):
    print(f"{time.strftime('%Y-%m-%d %H:%M:%S')}  {msg}", flush=True)


def memory_mb():
    """(current, peak) resident memory of this process in MB; zeros where /proc is missing."""
    try:
        with open("/proc/self/status") as f:
            fields = dict(line.split(":", 1) for line in f)
        return int(fields["VmRSS"].split()[0]) // 1024, int(fields["VmHWM"].split()[0]) // 1024
    except (OSError, KeyError, ValueError):
        return 0, 0


def blob_clients(dest_blob):
    """The source container and the destination blob."""
    from azure.storage.blob import BlobClient, BlobServiceClient, ContainerClient

    conn = os.environ.get("GAMES_ARCHIVE_CONNECTION_STRING")
    if not conn:
        path = os.path.join(HERE, "archive_blob_config.json")
        if not os.path.exists(path):
            sys.exit("No blob access: set GAMES_ARCHIVE_CONNECTION_STRING or create archive_blob_config.json")
        with open(path, encoding="utf-8") as f:
            cfg = json.load(f)
        conn = cfg.get("connection_string")
    if conn:
        service = BlobServiceClient.from_connection_string(conn)
        return service.get_container_client(SOURCE_CONTAINER), service.get_blob_client(DEST_CONTAINER, dest_blob)
    return (
        ContainerClient(account_url=cfg["account_url"], container_name=SOURCE_CONTAINER, credential=cfg["games_sas"]),
        BlobClient(account_url=cfg["account_url"], container_name=DEST_CONTAINER, blob_name=dest_blob,
                   credential=cfg["archives_sas"]),
    )


class BlockBlobWriter(io.RawIOBase):
    """Write-only, unseekable file that uploads what it is given as blocks of a block blob."""

    def __init__(self, blob_client, block_size):
        self.blob = blob_client
        self.block_size = block_size
        self.buffer = bytearray()
        self.block_ids = []
        self.bytes_written = 0
        self.upload_seconds = 0.0

    def writable(self):
        return True

    def write(self, data):
        self.buffer += data
        self.bytes_written += len(data)
        while len(self.buffer) >= self.block_size:
            self._stage(self.buffer[: self.block_size])
            del self.buffer[: self.block_size]
        return len(data)

    def _stage(self, chunk):
        block_id = base64.b64encode(f"{len(self.block_ids):08d}".encode()).decode()
        started = time.time()
        self.blob.stage_block(block_id, bytes(chunk))
        self.upload_seconds += time.time() - started
        self.block_ids.append(block_id)

    def commit(self):
        from azure.storage.blob import BlobBlock, ContentSettings

        if self.buffer:
            self._stage(self.buffer)
            self.buffer = bytearray()
        self.blob.commit_block_list(
            [BlobBlock(block_id=b) for b in self.block_ids],
            content_settings=ContentSettings(content_type="application/zip"),
        )


def in_order(pool, items, fetch, window):
    """Run fetch over items on the pool, at most `window` at a time, yielding results in order."""
    pending = collections.deque()
    for item in items:
        pending.append((item, pool.submit(fetch, item)))
        if len(pending) >= window:
            first, future = pending.popleft()
            yield first, future
    while pending:
        first, future = pending.popleft()
        yield first, future


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--dest-blob", default=None,
                    help="name of the zip in the archives container (default tfmstats-game-logs-<utc date>.zip)")
    ap.add_argument("--prefix", default=None, help="only blobs whose name starts with this")
    ap.add_argument("--limit", type=int, default=None, help="stop after this many games (for a test)")
    ap.add_argument("--level", type=int, default=6, help="deflate level 1-9 (default 6)")
    ap.add_argument("--workers", type=int, default=8, help="parallel downloads (default 8)")
    ap.add_argument("--block-mb", type=int, default=32, help="upload block size in MB (default 32)")
    ap.add_argument("--progress-every", type=int, default=1000)
    args = ap.parse_args()

    if not args.dest_blob:
        args.dest_blob = time.strftime("tfmstats-game-logs-%Y-%m-%d.zip", time.gmtime())
    source, dest = blob_clients(args.dest_blob)

    def blobs():
        count = 0
        for props in source.list_blobs(name_starts_with=args.prefix):
            if not props.name.lower().endswith(".json"):
                continue
            yield props
            count += 1
            if args.limit and count >= args.limit:
                return

    def fetch(props):
        return source.download_blob(props.name, max_concurrency=1).readall()

    writer = BlockBlobWriter(dest, args.block_mb * 1024 * 1024)
    started = time.time()
    games = failed = 0
    raw_bytes = 0
    wait_seconds = zip_seconds = 0.0
    largest = 0
    failures = []

    log(f"Building {DEST_CONTAINER}/{args.dest_blob} from {SOURCE_CONTAINER}"
        f"{' prefix ' + args.prefix if args.prefix else ''}{f', first {args.limit}' if args.limit else ''}"
        f" (level {args.level}, {args.workers} downloads, {args.block_mb} MB blocks)")

    with ThreadPoolExecutor(max_workers=args.workers) as pool, \
            zipfile.ZipFile(writer, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=args.level) as archive:
        for props, future in in_order(pool, blobs(), fetch, window=args.workers * 2):
            t0 = time.time()
            try:
                data = future.result()
            except Exception as e:  # one unreadable blob must not cost the whole archive
                failed += 1
                failures.append(props.name)
                log(f"FAILED {props.name}: {type(e).__name__}: {e}")
                continue
            t1 = time.time()
            modified = props.last_modified
            info = zipfile.ZipInfo(props.name, date_time=(max(modified.year, 1980), modified.month, modified.day,
                                                          modified.hour, modified.minute, modified.second))
            info.compress_type = zipfile.ZIP_DEFLATED
            archive.writestr(info, data, compresslevel=args.level)
            t2 = time.time()
            wait_seconds += t1 - t0
            zip_seconds += t2 - t1
            games += 1
            raw_bytes += len(data)
            largest = max(largest, len(data))
            if games % args.progress_every == 0:
                elapsed = time.time() - started
                rss, peak = memory_mb()
                log(f"{games} games, {raw_bytes / 1e9:.2f} GB read, {writer.bytes_written / 1e9:.3f} GB written, "
                    f"{games / elapsed:.1f} games/s, {raw_bytes / 1e6 / elapsed:.0f} MB/s, "
                    f"memory {rss} MB (peak {peak}), largest game {largest / 1e6:.1f} MB")

    if games == 0:
        sys.exit("No games found; nothing written")
    writer.commit()

    elapsed = time.time() - started
    compress_seconds = zip_seconds - writer.upload_seconds
    log(f"Done: {games} games, {failed} failed, {raw_bytes / 1e9:.2f} GB read, "
        f"{writer.bytes_written / 1e9:.3f} GB written ({100 * writer.bytes_written / raw_bytes:.2f}%), "
        f"{len(writer.block_ids)} blocks, {elapsed:.0f} s")
    log(f"Memory peak {memory_mb()[1]} MB, largest game {largest / 1e6:.1f} MB")
    log(f"Rate: {games / elapsed:.1f} games/s, {raw_bytes / 1e6 / elapsed:.0f} MB/s read. "
        f"Main thread: {wait_seconds:.0f} s waiting for downloads, {compress_seconds:.0f} s compressing, "
        f"{writer.upload_seconds:.0f} s uploading")
    if failures:
        log(f"Failed blobs: {', '.join(failures[:20])}{' ...' if len(failures) > 20 else ''}")
        sys.exit(1)


if __name__ == "__main__":
    main()
