import { api } from "@/lib/api";

// The weekly zip of every collected game log. It is too large (over 13 GB) to fetch through the
// API or to hold in the page, so the Registry API hands out a link straight to blob storage,
// valid for a day, and the browser downloads it like any other file.
export type GameLogsArchive = {
  fileName: string;
  sizeInBytes: number;
  /** When the archive was built (ISO), if known. */
  createdAt: string | null;
  downloadUrl: string;
};

export async function getGameLogsArchive(): Promise<GameLogsArchive | null> {
  const res = await api.get("/api/game-logs-archive");
  const raw = res.data || {};
  if (!raw.success || !raw.downloadUrl) return null;
  return {
    fileName: raw.fileName,
    sizeInBytes: raw.sizeInBytes ?? 0,
    createdAt: raw.createdAt ?? null,
    downloadUrl: raw.downloadUrl,
  };
}

export function humanBytes(n: number | undefined): string {
  if (!n || n <= 0) return "0 B";
  const units = ["B", "KB", "MB", "GB", "TB"];
  let i = 0;
  let num = n;
  while (num >= 1024 && i < units.length - 1) {
    num /= 1024;
    i++;
  }
  return `${num.toFixed(1)} ${units[i]}`;
}

/** "Updated 6 Dec 2026 • 12.4 GB" */
export function archiveSummary(archive: GameLogsArchive): string {
  const size = humanBytes(archive.sizeInBytes);
  const built = archive.createdAt ? new Date(archive.createdAt) : null;
  if (!built || Number.isNaN(built.getTime())) return size;
  const date = built.toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric", timeZone: "UTC" });
  return `Updated ${date} • ${size}`;
}
