"""Match the system log with the exact clocks and processes in a benchmark."""
import json
import re
import sys

with open(sys.argv[1]) as data:
    rows = list(map(json.loads, data))
with open(sys.argv[2]) as log:
    lines = log.readlines()
markers = {}
for line in lines:
    match = re.search(r"Glancy\[(\d+):.*\] (view applied|window sample) (\d+)", line)
    if match:
        pid, label, stamp = match.groups()
        markers[int(pid), label, int(stamp)] = line

count = 0
for row in rows:
    if row.get("test") in ("cold-md", "hot-md", "cold-pdf"):
        assert row["sent"] <= row["start"] <= row["prepared"] <= row["applied"] <= row["observed"]
        for label, field in (("view applied", "applied"), ("window sample", "observed")):
            key = (row["pid"], label, row[field])
            if key not in markers:
                raise SystemExit(f"Missing system log entry {key}")
            print(markers[key], end="")
        count += 1
assert count == 90, count
