import os
import duckdb

DATA_DIR = os.environ.get(
    "PARQUET_DATA_DIR",
    os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "data"),
)
MEMORY_LIMIT = os.environ.get("PARQUET_MEMORY_LIMIT", "1GB")


def open_connection() -> duckdb.DuckDBPyConnection:
    # Handlers must call .cursor() on app.state.db before executing — query state lives
    # on the connection, so sharing it across FastAPI's thread pool races and returns
    # empty/wrong results. One cursor per request (or per query) is isolation enough.
    #
    # DuckDB's default memory limit is 80% of the machine's RAM, and the VM's 4 GB is shared with
    # the nightly fold and the scrape service's Chrome: unbounded, this process grew to 1.2 GB and
    # helped take the VM down on 2026-11-19. Beyond the limit a query spills to disk or fails.
    con = duckdb.connect(database=":memory:", read_only=False)
    con.execute(f"SET memory_limit='{MEMORY_LIMIT}'")
    return con


def parquet_path(table: str) -> str:
    return os.path.join(DATA_DIR, f"{table}.parquet")
