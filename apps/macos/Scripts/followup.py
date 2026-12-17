"""Reuse bench.Driver for Launch Services, clocks, probes and cleanup."""
import argparse
import hashlib
from pathlib import Path
import shutil
import statistics
import tempfile
import time

from bench import APP, Driver, MD, HOT, fingerprint, info, now
from followup_fixtures import create


def hot(d):
    assert (d.data / HOT).stat().st_size == 102400
    for group in range(1, 4):
        base = d.launch(MD, True)
        d.record("base", group=group, **base)
        durations = []
        for trial in range(1, 31):
            try:
                entry = d.launch(HOT)
                close = d.send("close", HOT)
                markers = [entry[k] for k in ("sent", "received", "start", "prepared", "applied", "observed")]
                assert markers == sorted(markers)
                assert entry["pid"] == base["pid"] and entry["windows"] == 2 and close["windows"] == 1
                spans = [(b-a)/1e6 for a, b in zip(markers, markers[1:])]
                d.record("hot-md", group=group, trial=trial, afterClose=close["windows"],
                         delivery=spans[0], scheduling=spans[1], preparation=spans[2],
                         display=spans[3]+spans[4], **entry)
                durations.append((markers[-1]-markers[0])/1e6)
            except Exception as exc:
                d.record("interrupted", group=group, trial=trial, error=str(exc))
                raise
        d.stop()
        print(group, statistics.median(durations), sorted(durations)[28], max(durations),
              sum(t > 150 for t in durations), flush=True)


def section(owner, tag="initial"):
    return (f"# {owner}\n\n## Repeated heading\n\n{owner} previous\n\n"
            f"Twin paragraph identical in each section.\n\n{owner} following {tag}\n\n"
            + "".join(f"{owner} body {i:02} · Reading position and marker.\n\n" for i in range(34)))


def saves(d):
    d.trace = True
    file = d.data / MD
    original = file.read_text()
    anchor = "锚点段落 3-6"
    d.launch(MD, True)
    d.send("anchor", MD, anchor)
    d.send("focus")
    time.sleep(.15)
    initial = d.state()
    d.check("anchor", initial["top"].startswith(anchor), state=initial)

    def write(text, atomic=True):
        if atomic:
            pending = file.with_suffix(".pending")
            pending.write_text(text)
            pending.replace(file)
        else:
            file.write_text(text)
        return now()

    def check_frame(case, stamp, top, expected_version, name=MD):
        image = None
        try:
            ready = d.wait("ready", timeout=.55)
            observed = ready["observed"]
        except TimeoutError:
            # A glyph update can be visible without NSTextView.draw running again.
            # Keep the probe failure and a separate, time-bounded image for human review.
            previous = set(d.tmp.glob("check-*.png"))
            snapshot = d.send("snapshot", name)
            image, = set(d.tmp.glob("check-*.png")) - previous
            observed = snapshot["time"]
            d.record("manual-frame", case=case, snapshot=snapshot, image=image.name, ms=(observed-stamp)/1e6)
            ready = d.wait(("ready", "timeout"))
            if ready["event"] == "timeout":
                d.record("probe-timeout", case=case, data=ready)
                ready = None
            assert snapshot["version"] == expected_version
            print("Review image:", image.name, "for", case, flush=True)
        time.sleep(.23)
        state = d.state(name)
        latency = (observed - stamp) / 1e6
        ok = (state["top"].startswith(top) and state["version"] == expected_version and
              not state["warning"] and state["focused"] and 0 < latency < 1000)
        d.check(case + (" state only" if image else ""), ok, saved=stamp, ms=latency, ready=ready, state=state)
        return state

    def version(label):
        return (f"# Added {label}\n\n" + original.replace("观测记录 3-7", f"VISIBLE {label} · 观测记录 3-7"))

    for i, label in enumerate("ABC", 2):
        check_frame(label, write(version(label), label != "C"), anchor, i)
    first = write(version("early"))
    time.sleep(.04)
    second = write(version("final"))
    d.record("burst", intervalMs=(second-first)/1e6)
    check_frame("coalesced", second, anchor, 5)

    d.stop()
    # An inserted same-named sibling takes the old numeric index.
    file = d.data / HOT
    write(section("WEST"))
    d.launch(HOT, True)
    d.send("anchor", HOT, "Twin paragraph")
    d.send("focus", HOT)
    time.sleep(.15)
    before = d.state(HOT)
    d.send("snapshot", HOT)
    stamp = write(section("EAST") + section("WEST", "after"))
    repeated = check_frame("identical text", stamp, "Twin paragraph", 2, HOT)
    d.check("correct owner", before["top"].startswith("Twin paragraph") and repeated["fraction"] > .45,
            before=before, after=repeated)
    d.stop()


def pdf_range(d):
    d.trace = True
    create(d.data)
    for kind in ("text", "mixed", "highlight", "form", "action"):
        name = f"{kind}.pdf"
        protected = kind in ("form", "action")
        result = d.launch(name, cold=True, event="error" if protected else "ready")
        d.record("open", kind=kind, sha256=hashlib.sha256((d.data/name).read_bytes()).hexdigest(), **result)
        if protected:
            d.check(kind, "主动内容" in result["reason"] and result["version"] == 0)
            d.send("snapshot", name)
            snapshot, = d.tmp.glob("check-*.png")
            snapshot.rename(d.tmp / f"{kind}-blocked.png")
        else:
            d.send("find", name, "Budget")
            match = d.state(name, lambda s: s.get("selection") == "Budget")
            value = d.send("copy", name, "72846")["copy"]
            d.check(kind, match["hits"] == 1 and value == "72846", state=match, copied=value)
            if kind == "mixed":
                d.send("find", name, "314")
                time.sleep(.35)
                scan = d.state(name)
                number = d.send("copy", name, "314")["copy"]
                d.check("raster-only", scan["hits"] == 0 and not number, state=scan, copied=number)
        d.stop()


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("group", choices=["hot", "saves", "pdf"])
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    args.out.mkdir(parents=True)
    with tempfile.TemporaryDirectory(prefix="glancy-bench-", dir="/private/tmp") as tmp:
        driver = Driver(Path(tmp), args.out)
        driver.record("environment", hardware=info(["sysctl", "-n", "machdep.cpu.brand_string", "hw.memsize"]),
                      macOS=info(["sw_vers"]), power=info(["pmset", "-g", "batt"]),
                      modes=info(["pmset", "-g", "custom"]), samples=fingerprint(driver.data),
                      executable=hashlib.sha256((APP/"Contents/MacOS/Glancy").read_bytes()).hexdigest())
        try:
            {"hot": hot, "saves": saves, "pdf": pdf_range}[args.group](driver)
        except Exception as exc:
            driver.record("failure", error=str(exc))
            raise
        finally:
            driver.stop()
            for pattern in ("*.png", "*.log"):
                for path in driver.tmp.glob(pattern):
                    shutil.copy(path, args.out)
            driver.record("end", power=info(["pmset", "-g", "batt"]), failedChecks=driver.failures)
        if driver.failures:
            raise SystemExit(1)
