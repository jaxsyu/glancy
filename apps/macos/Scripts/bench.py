"""External Launch Services driver. Only edits files in its own temporary tree."""
import argparse
from clean import result_dir
from check_bundle import HELPERS
from contextlib import contextmanager
import ctypes
import hashlib
import json
import os
from pathlib import Path
import plistlib
import shutil
import signal
import startup_timing
import subprocess as sp
import tempfile
import time

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / "out/GlancyBench.app"
BENCH_ID = "org.glancy.reader.bench"
MD, PDF, HOT = "sample.md", "sample.pdf", "second.markdown"

# Python 3.9 on Darwin may subtract its own process start from monotonic_ns.
lib = ctypes.CDLL("/usr/lib/libSystem.B.dylib")
lib.mach_absolute_time.restype = ctypes.c_uint64
ratio = (ctypes.c_uint32 * 2)()
lib.mach_timebase_info(ctypes.byref(ratio))


def now():
    return lib.mach_absolute_time() * ratio[0] // ratio[1]


def info(command):
    return sp.check_output(command, text=True).strip()


def fingerprint(folder):
    return {f.name: [f.stat().st_size, f.stat().st_mtime_ns, hashlib.sha256(f.read_bytes()).hexdigest()]
            for f in sorted(folder.iterdir())}


def action_pdf(*, chained=False):
    # A valid one-page file with a harmless named OpenAction. No external destination.
    objects = [
        b"<< /Type /Catalog /Pages 2 0 R /OpenAction << /S /Named /N /FirstPage >> >>",
        b"<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>",
    ]
    if chained:
        objects[0] = objects[0].replace(b"/FirstPage", b"/FirstPage /Next << /S /Launch >>")
    body = b"%PDF-1.4\n"
    offsets = []
    for i, obj in enumerate(objects, 1):
        offsets.append(len(body))
        body += f"{i} 0 obj\n".encode() + obj + b"\nendobj\n"
    start = len(body)
    body += b"xref\n0 4\n0000000000 65535 f \n"
    for offset in offsets:
        body += f"{offset:010d} 00000 n \n".encode()
    return body + f"trailer\n<< /Size 4 /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n".encode()


def private_temp():
    # TMPDIR can be overridden by a shell, including to point at the Desktop.
    system = sp.check_output(["/usr/bin/getconf", "DARWIN_USER_TEMP_DIR"], text=True, env={}).strip()
    if not system.startswith("/"):
        raise RuntimeError("Missing system temporary directory")
    root = Path(system).resolve(strict=True)
    if root.stat().st_uid != os.getuid() or any(
            root.is_relative_to((Path.home() / name).resolve())
            for name in ("Desktop", "Documents", "Downloads")):
        raise RuntimeError("Unsafe Bench temporary directory")
    return root


@contextmanager
def workspace(output, *, relocated=False):
    # Only the driver writes the archive. The app never needs its path.
    prefix = "glancy-bench-异地 " if relocated else "glancy-bench-"
    with tempfile.TemporaryDirectory(prefix=prefix, dir=private_temp()) as temp:
        folder = Path(temp)
        # One disposable key per group, shared across its launches only.
        with open(folder / "memory-key", "xb", opener=lambda path, flags: os.open(path, flags, 0o600)) as key:
            key.write(os.urandom(32))
        yield folder


def bench_copy(tmp):
    if (tmp.parent != private_temp() or not tmp.name.startswith("glancy-bench-")
            or tmp.resolve(strict=True) != tmp or tmp.stat().st_uid != os.getuid()
            or tmp.stat().st_mode & 0o077):
        raise RuntimeError("Invalid Bench workspace")
    target = tmp / ("改名 阅读器.app" if tmp.name.startswith("glancy-bench-异地 ") else "GlancyBench.app")
    if APP.is_symlink() or any(f.is_symlink() for f in APP.rglob("*")):
        raise RuntimeError("Unexpected link in Bench bundle")
    if plistlib.loads((APP / "Contents/Info.plist").read_bytes())["CFBundleIdentifier"] != BENCH_ID:
        raise RuntimeError("Not GlancyBench")
    shutil.copytree(APP, target)
    sp.run(["/usr/bin/codesign", "--verify", "--strict", "--deep", target], check=True)
    for source in APP.rglob("*"):
        if source.is_file() and source.read_bytes() != (target / source.relative_to(APP)).read_bytes():
            raise RuntimeError("Bench bundle changed during staging")
    return target


class Driver:
    def __init__(self, tmp, output):
        self.tmp, self.output = tmp, output
        self.pid = None
        self.app = bench_copy(tmp)
        self.sender = self.tmp / "BenchOpen"
        sp.run(["swiftc", "-module-cache-path", ROOT / ".build/modules", ROOT / "Scripts/BenchOpen.swift",
                "-o", self.sender], check=True)
        self.data = tmp / "data"
        shutil.copytree(ROOT / "fixtures", self.data)
        self.trace = False
        self.failures = 0
        self.last_ping = 0

    @property
    def executable_sha256(self):
        # The output bundle may already have been replaced by another build.
        return hashlib.sha256((self.app / "Contents/MacOS/Glancy").read_bytes()).hexdigest()

    def record(self, name, **fields):
        with (self.output / "raw.jsonl").open("a") as log:
            print(json.dumps(dict(test=name, **fields), ensure_ascii=False, sort_keys=True), file=log)

    def check(self, label, passed, **details):
        self.record(label, passed=bool(passed), **details)
        if not passed:
            self.failures += 1
        print("PASS" if passed else "FAIL", label, "" if passed else str(details)[:550], flush=True)

    def wait(self, event, timeout=12):
        expected = (event,) if isinstance(event, str) else event
        until = time.monotonic() + timeout
        while time.monotonic() < until:
            # A small failed read can finish before the driver polls its command
            # acknowledgement. Consume pid-sequence files in emission order.
            for f in sorted(self.tmp.glob("*.json"), key=lambda p: (len(p.name), p.name)):
                message = json.loads(f.read_text())
                f.unlink()
                if message["pid"] != self.pid:
                    raise RuntimeError("Unexpected process " + str(message))
                if message["event"] in expected:
                    return message
                self.record("unexpected", expected=event, data=message)
                if message["event"] in ("error", "timeout", "missing", "empty"):
                    raise RuntimeError(str(message))
            time.sleep(.004)
        raise TimeoutError(f"Waiting for {event}, pid {self.pid}")

    def verify_process(self, pid):
        path = ctypes.create_string_buffer(4096)
        if not pid or pid <= 0 or lib.proc_pidpath(pid, path, len(path)) <= 0:
            raise ProcessLookupError("No Bench process")
        if Path(os.fsdecode(path.value)) != self.app / "Contents/MacOS/Glancy":
            raise RuntimeError("Unexpected executable for Bench PID")

    def launch(self, name, cold=False, event="ready", folder=None, *, foreground=False):
        assert not cold or not self.pid
        if self.pid is not None:
            self.verify_process(self.pid)
        elif not cold:
            raise RuntimeError("Warm launch requires an existing Bench process")
        cmd = [self.sender, self.app, "cold" if cold else "warm", "front" if foreground else "back"]
        if name:
            path = (folder or self.data) / name
            if not path.resolve().is_relative_to(self.tmp):
                raise ValueError("Document outside the Bench workspace")
            cmd.append(path)
        env = dict(os.environ, GLANCY_BENCH_DIR=str(self.tmp), TMPDIR=str(self.tmp.parent))
        if self.pid is not None:
            env["GLANCY_BENCH_PID"] = str(self.pid)
        if self.trace:
            env["GLANCY_TRACE"] = "1"
        sent = now()
        result = sp.check_output(cmd, cwd=self.tmp, env=env, timeout=30).split()
        if not result or not result[0].isdigit():
            raise ValueError("Missing BenchOpen PID")
        pid = int(result[0])
        self.verify_process(pid)
        if self.pid is not None and self.pid != pid:
            raise RuntimeError("Unexpected Bench relaunch")
        self.pid = pid
        if len(result) != 2 or not result[1].isdigit():
            raise ValueError("Missing or malformed BenchOpen request timestamp")
        request = int(result[1])
        reply = self.wait(event, 30)
        if reply["file"] != name or not sent <= request <= reply["time"] <= now():
            raise ValueError("Mismatched BenchOpen document or request clock")
        if reply["event"] == "ready":
            reply.update(sent=sent, request=request, requestPID=pid)
            reply.update(startup_timing.measure(reply))
        return reply

    def send(self, action, name=MD, value="", *, error_first=False):
        self.verify_process(self.pid)
        (self.tmp / "command").write_text("|".join([action, name, str(value)]))
        os.kill(self.pid, signal.SIGUSR1)
        if error_first:
            # A synchronous relocation conflict is reported before the command returns.
            error = self.wait("error")
            self.wait(action)
            return error
        if action != "quit" and (action, value) != ("key", "q"):
            return self.wait(action)

    def stop(self, *, shortcut=None):
        if self.pid:
            try:
                if shortcut:
                    self.send("key", shortcut, "q")
                else:
                    self.send("quit")
                for _ in range(300):
                    time.sleep(.01)
                    os.kill(self.pid, 0)
                raise TimeoutError("Glancy did not exit")
            except ProcessLookupError:
                self.pid = None

    def state(self, name=MD, condition=None, timeout=3):
        end = time.monotonic() + timeout
        while True:
            sent = now()
            result = self.send("state", name)
            self.last_ping = max(self.last_ping, (now() - sent) / 1e6)
            if condition is None or condition(result) or time.monotonic() > end:
                return result
            time.sleep(.03)

    def enable_history(self, name=MD):
        before = self.state(name, lambda s: s["menuReady"])
        assert before["menuReady"] and not before["memory"], before
        assert self.send("toggleMemory", name)["title"] == "记住阅读位置"
        after = self.state(name, lambda s: s["menuReady"] and s["memory"])
        assert after["menuReady"] and after["memory"] and not after["sheet"], after

    def images_ready(self, name=MD):
        # Image assertions wait separately. Never shift the ready/updated clock.
        state = self.state(name, lambda s: s["pendingImages"] == 0)
        assert not state["pendingImages"], state
        return state

    def rss(self):
        return int(info(["ps", "-p", str(self.pid), "-o", "rss="])) * 1024

    def helper_rss(self):
        # Point samples outside the timed intervals. A helper can exit between queries.
        children = sp.run(["pgrep", "-P", str(self.pid)], capture_output=True, text=True)
        if children.returncode == 1:
            return {}
        children.check_returncode()
        samples = {}
        for pid in children.stdout.split():
            path = ctypes.create_string_buffer(4096)
            if lib.proc_pidpath(int(pid), path, len(path)) <= 0:
                continue
            binary = Path(os.fsdecode(path.value))
            if binary.name not in HELPERS or binary.parent != self.app / "Contents/Helpers":
                raise RuntimeError("Unexpected Bench child executable")
            rss = sp.run(["ps", "-p", pid, "-o", "rss="], capture_output=True, text=True)
            if rss.returncode == 0:
                samples[pid] = dict(helper=binary.name, bytes=int(rss.stdout) * 1024)
            elif rss.returncode != 1:
                rss.check_returncode()
        return samples

    def functional(self):
        self.trace = True
        first = self.launch(MD, True)
        self.record("first-md", **first, helperRSS=self.helper_rss())
        state = self.images_ready()
        self.check("TK2 + image policy", state["beforeTK2"] and state["afterTK2"] and state["hasTable"]
                   and state["picture"] == [True, False], state=state)
        self.launch(MD, event="focused")
        again = self.state()
        self.check("same window", again["windows"] == 1 and state["window"] == again["window"], state=again)
        for selection, expected in [("段落 Alpha~复制起点", ["English text。", "\n复制起点"]),
                                    ("复制起点~复制终点", ["Beta", "表格末列值", "Gamma"]),
                                    ("func read", ["\n    let text", "\n    print(text)\n}\n"])]:
            result = self.send("copy", MD, selection)["copy"]
            self.check("copy " + selection, all(x in result for x in expected), content=result)
        self.send("focus")
        self.send("find", MD, "Notes")
        self.state(condition=lambda s: s["hits"] > 1)
        self.send("next")
        forward = self.state()
        self.send("back")
        back = self.state()
        self.check("bidirectional", forward["index"] == 1 and back["index"] == 0,
                   forward=forward, back=back)
        for key in ["表格末列值", "代码末尾词"]:
            self.send("rapid", MD, key)
            found = self.state(condition=lambda s: s.get("visible") and s["selection"] == key)
            self.check("visible " + key, found["hits"] == 1 and found["selection"] == key and found["visible"]
                       and found["offset"] > 0 and found["viewport"] == found["width"], state=found)
            time.sleep(.08)
            self.send("snapshot")
        self.send("find")
        self.send("anchor", MD, "锚点段落")
        before = self.state()
        self.record("first-pdf", **self.launch(PDF))
        start = self.state(PDF)
        self.send("zoom", PDF)
        self.send("jump", PDF, 42)
        page = self.state(PDF, lambda s: s["page"] == 42)
        self.check("PDF zoom and jump", page["page"] == 42 and page["pages"] == 50
                   and page["zoom"] > start["zoom"] and page["windows"] == 2, state=page)
        self.send("find", PDF, "维护成本")
        match = self.state(PDF, lambda s: s["hits"] > 0)
        self.send("snapshot", PDF)
        number = self.send("copy", PDF, "72846")["copy"]
        self.check("PDF match + copy", match["selection"] == "维护成本" and number == "72846",
                   state=match, copied=number)
        self.send("close", PDF)
        after = self.state()
        self.check("independent windows", before["top"] == after["top"] and after["top"].startswith("锚点段落"),
                   before=before, after=after)
        self.refresh()
        active = self.data / "action.pdf"
        active.write_bytes(action_pdf())
        safe = self.launch(active.name)
        self.check("Passive PDF initial page", safe["version"] == 1 and safe["page"] == 1, result=safe)
        self.send("close", active.name)
        active = self.data / "chained.pdf"
        active.write_bytes(action_pdf(chained=True))
        denied = self.launch(active.name, event="error")
        self.check("PDF actions blocked", "主动内容" in denied["reason"], result=denied)
        self.stop()
        self.trace = False
        ro = self.tmp / "readonly"
        ro.mkdir()
        for name in [HOT, PDF, "sample.png"]:
            shutil.copy(self.data / name, ro)
            (ro / name).chmod(0o444)
        ro.chmod(0o555)
        try:
            before = fingerprint(ro)
            self.launch(HOT, True, folder=ro)
            self.send("find", HOT, "Notes")
            assert self.state(HOT, lambda s: s["hits"] > 1)["hits"] > 1
            self.send("next", HOT)
            hit = self.state(HOT)
            self.send("back", HOT)
            first = self.state(HOT)
            copied = self.send("copy", HOT, "复制起点~复制终点")["copy"]
            self.send("anchor", HOT, "锚点段落")
            self.send("width", HOT, 650)
            self.send("pageDown", HOT)
            scrolled = self.state(HOT)
            self.check("T01 Markdown", hit["index"] == 1 and first["index"] == 0
                       and "表格末列值" in copied and scrolled["fraction"] > 0
                       and scrolled["picture"] == [True, False], state=scrolled)
            self.launch(PDF, folder=ro)
            start = self.state(PDF)
            self.send("zoom", PDF)
            self.send("jump", PDF, 42)
            self.send("find", PDF, "维护成本")
            match = self.state(PDF, lambda s: s["selection"] == "维护成本")
            copied = self.send("copy", PDF, "72846")["copy"]
            self.check("T01 PDF", match["page"] == 42 and match["zoom"] > start["zoom"]
                       and match["selection"] == "维护成本" and copied == "72846", state=match)
            for name in [HOT, PDF]:
                self.send("reload", name)
                update = self.wait("updated")
                self.check("T01 reload " + name, update["file"] == name and update["version"] == 2
                           and not self.state(name)["warning"] and fingerprint(ro) == before)
            assert self.send("close", PDF)["detached"]
            assert self.send("close", HOT)["detached"]
            self.stop()
            after = fingerprint(ro)
            self.check("read-only", before == after, before=before, after=after)
        finally:
            ro.chmod(0o755)

    def refresh(self):
        path = self.data / MD
        source = path.read_text()
        def replace(text):
            pending = path.with_suffix(".pending")
            pending.write_text(text)
            pending.replace(path)
            return now()

        self.send("focus")
        before = self.state()
        path.write_bytes(b"")
        error = self.wait("error")
        blank = self.state()
        self.check("empty kept", blank["version"] == before["version"] and blank["warning"]
                   and blank["top"] == before["top"], state=blank, error=error)
        revised = "## Insert 1\n\nFirst.\n\n## Insert 2\n\nSecond.\n\n" + source
        replace(revised.replace("观测记录 3-7", "VISIBLE early · 观测记录 3-7") + "\nolder\n")
        time.sleep(.04)
        revised = revised.replace("观测记录 3-7", "VISIBLE final · 观测记录 3-7")
        saved = replace(revised)
        ready = self.wait("updated")
        time.sleep(.25)
        current = self.state()
        duration = (ready["observed"] - saved) / 1e6
        self.check("refresh", current["top"].startswith("锚点段落") and current["version"] == before["version"] + 1
                   and ready["version"] == current["version"] and ready.get("visibleMarker") == "VISIBLE final"
                   and (self.tmp / ready["image"]).is_file() and current["top"] == before["top"]
                   and not current["warning"] and 0 < duration < 1000 and current["focused"] and before["focused"],
                   saved=saved, ms=duration, ready=ready, before=before, after=current)
        reduced = "\n".join(row for row in revised.split("\n") if not row.startswith("锚点段落"))
        replace(reduced)
        self.wait("updated")
        section = self.state()
        self.check("section", section["top"].startswith("第3节"), state=section)
        replace(reduced[:reduced.index("## 第3节")] + reduced[reduced.index("## 第4节"):])
        self.wait("updated")
        ratio = self.state()
        self.check("fraction", ratio["mode"] == "fraction" and abs(ratio["fraction"] - section["fraction"]) < .025,
                   state=ratio, previous=section["fraction"])
        path.write_bytes(b"\xff\xfe\xff")
        failure = self.wait("error")
        failed = self.state()
        self.check("failed read", failed["version"] == ratio["version"] and failed["warning"]
                   and failed["top"] == ratio["top"], state=failed, error=failure)
        path.write_text(source)
        self.wait("updated")
        self.check("rebound", not self.state()["warning"])

    def startup(self, count, *, markdown_only=False):
        cases = [("cold-md", MD), ("hot-md", HOT)]
        if not markdown_only:
            cases.append(("cold-pdf", PDF))
        for title, name in cases:
            hot = name == HOT
            if hot:
                self.launch(MD, True)
            rows = []
            for trial in range(1, count + 1):
                entry = self.launch(name, cold=not hot)
                assert entry["windows"] == 1 + int(hot)
                entry["trial"] = trial
                self.record(title, **entry)
                rows.append(entry)
                if hot:
                    assert self.send("close", name)["windows"] == 1
                else:
                    self.stop()
            self.stop()
            startup_timing.report(title, rows)

    def settled_state(self, name, trial, closed):
        # Use the close acknowledgement as the origin, not the 350 ms poll.
        time.sleep(max(0, 3 - (now() - closed) / 1e9))
        sent = now()
        state = self.state()
        ping = (now() - sent) / 1e6
        row = dict(file=name, trial=trial, closed=closed, state=state, rss=self.rss(),
                   stateMs=ping, sinceCloseMs=(state["time"] - closed) / 1e6)
        with (self.output / "checkpoints.jsonl").open("a") as log:
            print(json.dumps(row, ensure_ascii=False, sort_keys=True), file=log)
        # Inspect allocator totals only after recording the settled measurements.
        with (self.output / f"{name}-{trial}.vmmap").open("w") as log:
            sp.run(["/usr/bin/vmmap", "-summary", str(self.pid)], stdout=log, stderr=sp.STDOUT)
        return row

    def stability(self, count, checkpoints=False):
        for name, key in [("long.md", "EndMarker"), ("long.pdf", "LastPageToken")]:
            main = self.launch(MD, True)
            self.record("baseline", file=name, rss=self.rss(), ready=main)
            for trial in range(1, count + 1):
                ready = self.launch(name)
                self.last_ping = 0
                start = now()
                self.send("find", name, key)
                found = self.state(name, lambda s: s.get("selection") == key, timeout=15)
                if name.endswith("pdf"):
                    self.send("jump", name, 500)
                    end = self.state(name, lambda s: s["page"] == 500)
                    jumped = end["page"] == 500
                else:
                    jumped = found.get("visible", False) and found["fraction"] > .9
                elapsed = (now() - start) / 1e6
                used = self.rss()
                close = self.send("close", name, "layouts")
                closed = close["time"]
                time.sleep(.35)
                remaining = self.state()
                ok = (found.get("selection") == key and jumped and ready["windows"] == 2
                      and ready["readerID"] == found["readerID"] == close["readerID"]
                      and close["detached"] and close["windows"] == remaining["windows"] == 1
                      and remaining["readerID"] == main["readerID"]
                      and (name.endswith("pdf") or close["trackedLayouts"] > 0))
                self.record("stability", file=name, trial=trial, ready=ready, state=found, rss=used,
                            close=close, windowsAfter=remaining["windows"], readerAfter=remaining["readerID"],
                            sinceCloseMs=(remaining["time"] - closed) / 1e6, jumped=jumped,
                            after=self.rss(), footprintAfter=remaining["footprint"], retained=remaining["retained"],
                            passed=ok, searchJumpMs=elapsed, maxStateMs=self.last_ping)
                print(name, trial, ready["ms"], round(elapsed), ok, flush=True)
                if not ok:
                    self.failures += 1
                if checkpoints and trial % 20 == 0:
                    point = self.settled_state(name, trial, closed)
            if checkpoints:
                self.record("settled", **point)
                # Preserve final live allocations and stacks before the process exits.
                with (self.output / f"{name}.heap").open("w") as log:
                    sp.run(["/usr/bin/heap", "-s", "--noContent", str(self.pid)], stdout=log, stderr=sp.STDOUT)
                sp.run(["/usr/bin/sample", str(self.pid), "1", "-file", str(self.output / f"{name}.sample")])
            else:
                time.sleep(3)
                rss, state = self.rss(), self.state()
                self.record("settled", file=name, rss=rss, state=state,
                            sinceCloseMs=(state["time"] - closed) / 1e6, helperRSS=self.helper_rss())
            self.stop()

    def idle(self):
        for name in [MD, PDF]:
            ready = self.launch(name, True)
            time.sleep(2)
            before = self.state(name)
            time.sleep(5)
            after = self.state(name)
            pct = (after["cpuSeconds"] - before["cpuSeconds"]) * 1e11 / (after["time"] - before["time"])
            self.record("idle", file=name, ready=ready, cpuPercent=pct, before=before, after=after,
                        rss=self.rss(), helperRSS=self.helper_rss())
            self.stop()


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("group", choices=["functional", "startup", "md-startup", "stability", "idle", "all"])
    parser.add_argument("--rounds", type=int)
    parser.add_argument("--checkpoints", action="store_true", help="Sample 3 seconds after every 20th close")
    args = parser.parse_args()
    if args.checkpoints and (args.group != "stability" or not args.rounds or args.rounds < 20 or args.rounds % 20):
        parser.error("--checkpoints requires stability and --rounds in multiples of 20")
    with result_dir(args.group) as output, workspace(output) as temp:
        driver = Driver(Path(temp), output)
        driver.record("environment", build=driver.app.name, checkpoints=args.checkpoints, startupClock=2,
                      skipRelief=os.getenv("GLANCY_BENCH_NO_RELIEF") == "1",
                      macOS=info(["sw_vers"]), hardware=info(["sysctl", "-n", "machdep.cpu.brand_string", "hw.memsize"]),
                      power=info(["pmset", "-g", "batt"]), modes=info(["pmset", "-g", "custom"]),
                      samples=fingerprint(driver.data), executable=driver.executable_sha256)
        try:
            if args.group in ["functional", "all"]:
                driver.functional()
            if args.group == "md-startup":
                driver.startup(args.rounds or 30, markdown_only=True)
            if args.group in ["startup", "all"]:
                driver.startup(args.rounds or 30)
            if args.group in ["idle", "all"]:
                driver.idle()
            if args.group in ["stability", "all"]:
                driver.stability(args.rounds or 20, args.checkpoints)
        except Exception as exc:
            driver.record("failure", message=str(exc))
            raise
        finally:
            for pattern in ("*.png", "*.log"):
                for file in driver.tmp.glob(pattern):
                    shutil.copy(file, output)
            driver.record("end", power=info(["pmset", "-g", "batt"]), failedChecks=driver.failures)
            driver.stop()
        if driver.failures:
            raise SystemExit(1)
