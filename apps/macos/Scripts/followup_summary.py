"""Summarize follow-up JSONL. Durations use raw clock differences, including slow samples."""
import json
from pathlib import Path
from statistics import median
import sys

MIB = 1024 ** 2


def trend(values):
    # Least-squares slope for 20 consecutive observations.
    mid = (len(values) - 1) / 2
    return sum((i-mid)*v for i, v in enumerate(values)) / sum((i-mid)**2 for i in range(len(values)))


def summarize(file):
    rows = list(map(json.loads, file.read_text().splitlines()))
    print(file.name, rows[0]["executable"])
    for row in rows:
        if row.get("passed") is False or row["test"] in ("interrupted", "failure", "unexpected", "probe-timeout"):
            print("Failed or unexpected:", row["test"], row.get("case", ""))
    assert rows[-1]["test"] == "end", "incomplete file"
    hot = [r for r in rows if r["test"] == "hot-md"]
    if hot and "group" in hot[0]:
        assert len(hot) == 90 and len({r["pid"] for r in hot}) == 3
        for group in (1, 2, 3):
            trials = [r for r in hot if r["group"] == group]
            assert [r["trial"] for r in trials] == list(range(1, 31))
            base = next(r for r in rows if r["test"] == "base" and r["group"] == group)
            assert {r["pid"] for r in trials} == {base["pid"]} and base["windows"] == 1
            times = [(r["observed"] - r["sent"])/1e6 for r in trials]
            print(f"Group {group}: median {median(times):.3f}, P95 {sorted(times)[28]:.3f}, "
                  f"max {max(times):.3f}, >150 {sum(t > 150 for t in times)}")
            phases = ("delivery", "scheduling", "preparation", "display")
            print("  stage medians", [round(median(r[k] for r in trials), 3) for k in phases])
            for row, elapsed in zip(trials, times):
                assert row["windows"] == 2 and row["afterClose"] == 1 and row["scrollable"]
                stamps = [row[k] for k in ("sent", "received", "start", "prepared", "observed")]
                assert stamps == sorted(stamps) and row["prepared"] <= row["applied"] <= row["observed"]
                for phase, start, end in zip(phases, stamps, stamps[1:]):
                    assert abs(row[phase] - (end-start)/1e6) < 1e-6
                if elapsed > 150:
                    print("  slow", row["trial"], round(elapsed, 3), [round(row[k], 3) for k in phases])
    elif hot:
        # First-round and full regression files go through summary.py as well.
        for row in hot:
            if row["observed"] - row["sent"] > 150_000_000:
                keys = ["sent", "received", "start", "prepared", "applied", "observed"]
                marks = [row[k] for k in keys if k in row]
                print("slow", row["trial"], "ms", (marks[-1]-marks[0])/1e6,
                      "spans", [(b-a)/1e6 for a, b in zip(marks, marks[1:])])
        return
    for name in ("long.md", "long.pdf"):
        data = [r for r in rows if r["test"] == "stability" and r["file"] == name]
        if not data:
            continue
        assert [r["trial"] for r in data] == list(range(1, 101))
        settled = next(r for r in rows if r["test"] == "settled" and r["file"] == name)
        assert all(r["ready"]["pid"] == settled["state"]["pid"] and r["ready"]["windows"] == 2 for r in data)
        print("  peak RSS/footprint", [round(settled["state"][k] / MIB, 2) for k in ("peakBytes", "peakFootprint")])
        print(name, "passed", sum(r["passed"] for r in data), "max open/search/state",
              [round(max(v), 2) for v in ([r["ready"]["ms"] for r in data],
               [r["searchJumpMs"] for r in data], [r["maxStateMs"] for r in data])])
        for key, final in (("after", settled["rss"]), ("footprintAfter", settled["state"]["footprint"])):
            values = [r[key] / MIB for r in data]
            print(f"  {key}: first20 {median(values[:20]):.2f}, last20 {median(values[-20:]):.2f}, "
                  f"last slope {trend(values[-20:]):+.3f} MiB/round, last {values[-1]:.2f}, "
                  f"settled {final/MIB:.2f}, max {max(values):.2f}")
            print("  20-round groups", [round(median(values[k:k+20]), 2) for k in range(0, 100, 20)])
        print("  retained", {tuple(r["retained"]) for r in data}, "settled", settled["state"]["retained"])


for name in sys.argv[1:]:
    summarize(Path(name))
