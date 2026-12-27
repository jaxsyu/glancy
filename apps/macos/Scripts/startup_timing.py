"""Validate and replay Bench startup clocks without launching Glancy."""
import argparse
from itertools import groupby
import json
from pathlib import Path
from statistics import median

CASES = {"cold-md": ("sample.md", 500), "hot-md": ("second.markdown", 150),
         "cold-pdf": ("sample.pdf", 800)}
SPANS = {"sentRequestMs": ("sent", "request"), "requestReceivedMs": ("request", "received"),
         "receivedObservedMs": ("received", "observed"), "requestObservedMs": ("request", "observed")}
REQUEST_FIELDS = {"request", "requestPID", *SPANS}
APP_CLOCKS = ("received", "start", "prepared", "applied", "observed", "time")
NS_PER_MS = 1_000_000


def _durations(row, current):
    if row.get("event") != "ready" or not row.get("file"):
        raise ValueError("Expected a document ready event")
    pid = row.get("pid")
    if type(pid) is not int or pid <= 0 or (current and (
            type(row.get("requestPID")) is not int or row["requestPID"] != pid)):
        raise ValueError("Missing or mismatched request PID")
    clocks = ("sent", "request") if current else ("sent",)
    stamps = [row.get(key) for key in clocks + APP_CLOCKS]
    if any(type(t) is not int or not 0 < t < 2**64 for t in stamps) or stamps != sorted(stamps):
        raise ValueError(f"Expected ordered integer nanoseconds for {clocks + APP_CLOCKS}")
    ms = round((row["observed"] - row["sent"]) / NS_PER_MS, 3)
    if not 0 < ms < 30000:
        raise ValueError("Opening outside the 30 s measurement interval")
    result = {"ms": ms}
    if current:
        result.update({key: (row[b] - row[a]) / NS_PER_MS for key, (a, b) in SPANS.items()})
    return result


def measure(row):
    """New launches always require the sender's request clock and target PID."""
    return _durations(row, True)


def report(title, rows):
    if title not in CASES or not rows:
        raise ValueError("Missing or unknown startup group")
    name, goal = CASES[title]
    hot = title == "hot-md"
    current = any(REQUEST_FIELDS.intersection(r) for r in rows)
    last = 0
    for trial, row in enumerate(rows, 1):
        expected = _durations(row, current)
        if any(type(row.get(k)) not in (float, int) or row[k] != v for k, v in expected.items()):
            raise ValueError(f"{title} #{trial} missing or inconsistent duration in ms")
        if current and (row.get("windowFrame") != [860, 710] or row.get("memory") is not False
                        or row.get("language") != "zh-Hans" or type(row.get("active")) is not bool):
            raise ValueError(f"{title} #{trial} unexpected startup environment")
        if (type(row.get("trial")) is not int or row["trial"] != trial or row["sent"] <= last
                or row.get("test", title) != title or row["file"] != name
                or row.get("windows") != 1 + hot or row.get("version") != 1
                or row.get("scrollable") is not True or type(row.get("contrast")) is not int or row["contrast"] < 22
                or not (row.get("page") == 1 if name.endswith(".pdf") else row.get("topBlock") == 0)
                or any(type(row.get(k)) is not int or row[k] <= 0 for k in ("peakFootprint", "peakBytes"))):
            raise ValueError(f"{title} #{trial} invalid trial order, document, first screen or memory")
        last = row["time"]
    n = len(rows)
    if len({r["pid"] for r in rows}) != (1 if hot else n):
        raise ValueError(f"{title} unexpected PID reuse or relaunch")
    peaks = [max(r[k] for r in rows) / 2**20 for k in ("peakFootprint", "peakBytes")]
    print(f"{title} n={n}, peak physical {peaks[0]:.2f} MiB, peak RSS {peaks[1]:.2f} MiB",
          f"active at observation {sum(r['active'] for r in rows)}/{n}" if current else "(legacy, no request clock)")
    starts = ["sent", "request"] if current else ["sent"]
    phases = list(zip(starts, starts[1:] + ["received"])) + [("received", "observed")]
    for a, b in [(start, "observed") for start in starts] + phases:
        # Rank the integer differences, never rounded values or sums of percentiles.
        ranked = sorted(rows, key=lambda r: r[b] - r[a])
        values = [r[b] - r[a] for r in ranked]
        p95 = f"{values[28] / NS_PER_MS:.3f}" if n == 30 else "-"
        stats = (f"  {a}→{b} ms  median {median(values) / NS_PER_MS:.3f}  P95 {p95}"
                 f"  max {values[-1] / NS_PER_MS:.3f}  first {(rows[0][b] - rows[0][a]) / NS_PER_MS:.3f}")
        if b == "observed" and a in starts:
            stats += f"  >{goal} ms {sum(v > goal * NS_PER_MS for v in values)}/{n}"
            if n == 30:
                r = ranked[28]
                stats += f"  #{r['trial']} " + "  ".join(
                    f"{x}→{y} {(r[y] - r[x]) / NS_PER_MS:.3f}" for x, y in phases)
        print(stats, flush=True)


def replay(path):
    rows = [json.loads(line) for line in path.read_text().splitlines()]
    if (len(rows) < 4 or rows[0].get("test") != "environment" or rows[-1].get("test") != "end"
            or rows[-1].get("failedChecks") != 0):
        raise ValueError("Incomplete or failed startup run")
    clock = rows[0].get("startupClock", 1)
    groups = [(key, list(g)) for key, g in groupby(rows[1:-1], key=lambda r: r.get("test"))]
    if ([key for key, _ in groups] not in (list(CASES), list(CASES)[:2])
            or len({len(g) for _, g in groups}) != 1):
        raise ValueError("Expected consecutive startup or md-startup groups of equal length")
    if (type(clock) is not int or clock not in (1, 2)
            or any(bool(REQUEST_FIELDS.intersection(r)) != (clock == 2) for r in rows[1:-1])):
        raise ValueError("Missing or mixed startup clock versions")
    seen, last = set(), 0
    for title, group in groups:
        pids = {r.get("pid") for r in group}
        if seen & pids or group[0]["sent"] <= last:
            raise ValueError("Overlapping startup processes or groups")
        seen.update(pids)
        report(title, group)
        last = group[-1]["time"]


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("raw", type=Path)
    try:
        replay(parser.parse_args().raw)
    except (OSError, ValueError, KeyError, TypeError, AttributeError) as error:
        parser.error(str(error))
