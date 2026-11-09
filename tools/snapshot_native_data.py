"""Read-only, all-column SQLite digests for offline validation."""
import hashlib
import json
from pathlib import Path
import sqlite3
import sys


database = Path(sys.argv[1]).resolve()
with sqlite3.connect(database.as_uri() + "?mode=ro", uri=True) as connection:
    connection.execute("BEGIN")
    tables = [row[0] for row in connection.execute(
        "SELECT name FROM sqlite_master WHERE type='table' ORDER BY name")]
    snapshot = {}
    for table in tables:
        quoted = '"' + table.replace('"', '""') + '"'
        # Sort serialized rows instead of assuming a rowid or a particular
        # primary key. Include every column, including account timestamps.
        rows = sorted(repr(row) for row in connection.execute(f"SELECT * FROM {quoted}"))
        schema = connection.execute("SELECT sql FROM sqlite_master WHERE type='table' AND name=?", (table,)).fetchone()[0]
        snapshot[table] = {"rows": len(rows), "sha256": hashlib.sha256(
            repr((schema, rows)).encode("utf-8")).hexdigest()}
    print(json.dumps(snapshot, sort_keys=True))
