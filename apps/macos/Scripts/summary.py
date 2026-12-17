"""Recompute the statistics in the macOS PoC report from one complete run."""
import json
from statistics import median
import sys

with open(sys.argv[1]) as log:
    rows = list(map(json.loads, log))
mib = 1024 * 1024


def tests(key):
    return [row for row in rows if row["test"] == key]


failed = [r for r in rows if r.get("passed") is False or r["test"] in ("unexpected", "failure")]
print("Functional checks:", sum("passed" in r and r["test"] != "stability" for r in rows))
print("Failures or unexpected events:", len(failed))
for row in failed:
    print(row["test"], row.get("message", row.get("expected", "")))
for key, goal in [("cold-md", 500), ("hot-md", 150), ("cold-pdf", 800)]:
    group = tests(key)
    assert len(group) == 30
    assert len({row["pid"] for row in group}) == (1 if key == "hot-md" else 30)
    values = sorted((row["observed"] - row["sent"]) / 1e6 for row in group)
    print(f"{key}: median {median(values):.3f} ms, P95 {values[28]:.3f} ms, "
          f"margin {goal-values[28]:+.3f} ms, max {max(values):.3f} ms, "
          f"peak RSS {max(r['peakBytes'] for r in group)/mib:.1f} MiB")
    clocks = ["sent", "start", "prepared", "applied", "observed"]
    print("  stage medians (ms)", [round(median((r[b]-r[a])/1e6 for r in group), 2)
                                   for a, b in zip(clocks, clocks[1:])])
for row in tests("idle"):
    print(f"Idle {row['file']}: {row['cpuPercent']:.3f}% of one core, RSS {row['rss']/mib:.1f} MiB")
for row in tests("refresh"):
    print(f"Refresh {row['ms']:.3f} ms")
for name in ("long.md", "long.pdf"):
    group = [r for r in tests("stability") if r["file"] == name]
    assert len(group) == 20
    print(name, "completed", sum(bool(r["passed"]) for r in group),
          "peak RSS (MiB)", round(max(r["state"]["peakBytes"] for r in group)/mib, 1),
          "max open/search+jump/ping (ms)", [round(max(g), 1) for g in
            ([r["ready"]["ms"] for r in group], [r["searchJumpMs"] for r in group],
             [r["maxStateMs"] for r in group])])
    print("  RSS after close (MiB)", [round(r["after"]/mib, 1) for r in group])
    if "footprintAfter" in group[0]:
        print("  footprint after close (MiB)", [round(r["footprintAfter"]/mib, 1) for r in group])
        settled = next(r for r in tests("settled") if r["file"] == name)
        print("  after 3s: RSS/footprint/retained", round(settled["rss"]/mib, 1),
              round(settled["state"]["footprint"]/mib, 1), settled["state"]["retained"])
