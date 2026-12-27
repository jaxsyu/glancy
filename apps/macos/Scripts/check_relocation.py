"""Check trusted local products after relocation. Only --windows opens Bench."""
import argparse
import base64
import ctypes
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import time
from xml.etree import ElementTree

import bench
import check_bundle
import clean
from mermaid import wait_diagram
from syntax import fence
from validation import digest

CODE = "let n = 1"
FLOW = "flowchart LR\nA --> B"
INLINE, DISPLAY = "E=mc^2", r"\frac{1}{3}"
NAME = "异地 混排.md"


def snapshot(app):
    return digest(app), {p: p.lstat().st_mode for p in app.rglob("*")}


def release():
    with clean.locked(), tempfile.TemporaryDirectory(prefix="异地 验证 ", dir=bench.private_temp()) as tmp:
        app = Path(tmp) / "改名 普通版.app"
        shutil.copytree(bench.ROOT / "out/Glancy.app", app, symlinks=True)
        check_bundle.check(app)
        before = snapshot(app)

        def ask(helper, request):
            result = subprocess.run([app / "Contents/Helpers" / helper], cwd=tmp, check=True,
                                    capture_output=True, text=True, input=json.dumps(request) + "\n", timeout=6)
            return json.loads(result.stdout)

        runs = ask("GlancySyntax", ["swift", CODE])
        assert runs == [0, 3, 1, 8, 1, 4], runs
        svg = ElementTree.fromstring(ask("GlancyDiagram", FLOW))
        assert svg.tag.endswith("svg") and any(e.get("data-id") == "L_A_B_0" for e in svg.iter())
        print("Swift token ranges", runs, "Mermaid edge A → B")
        for tex, display in ((INLINE, False), (DISPLAY, True)):
            result = ask("GlancyMath", dict(tex=tex, display=display))
            width, height = result["width"], result["height"]
            pixels = base64.b64decode(result["pixels"], validate=True)
            assert len(pixels) == width * height and min(pixels) < max(pixels)
            if display:
                assert sum(max(pixels[y*width+7:(y+1)*width-7]) < 160 for y in range(height)) >= 2
            print(tex, width, height, "pixels", min(pixels), max(pixels))
        assert before == snapshot(app)
        print("Release contents and modes unchanged", before[0])


def children(d):
    # Capture the actual paths before the workers' two-second idle shutdown.
    missing = set(check_bundle.HELPERS)
    limit = time.monotonic() + 5
    while missing and time.monotonic() < limit:
        for helper in sorted(missing):
            query = subprocess.run(["pgrep", "-P", str(d.pid), "-x", helper], capture_output=True)
            if query.returncode == 1:
                continue
            query.check_returncode()
            pid = int(query.stdout)
            path = ctypes.create_string_buffer(4096)
            d.check(helper, bench.lib.proc_pidpath(pid, path, len(path)) > 0
                    and Path(os.fsdecode(path.value)) == d.app / "Contents/Helpers" / helper, pid=pid)
            missing.remove(helper)
        if missing:
            time.sleep(.03)
    if missing:
        raise AssertionError(f"Missing child processes: {sorted(missing)}")


def rendering(d, fallback):
    ready = d.launch(NAME, cold=True, foreground=True)
    if not fallback:
        children(d)
    d.check("readable body", ready["contrast"] >= 22 and ready["scrollable"]
            and d.send("measure", NAME, "普通正文")["visible"], pid=d.pid, contrast=ready["contrast"])
    diagram = wait_diagram(d, NAME, 0)
    limit = time.monotonic() + 5
    while True:
        syntax = d.send("syntax", NAME)
        code = next((b for b in syntax["blocks"] if b["label"] == "swift"), None)
        math = d.send("math", NAME, "0:")
        if (code and not code["pending"] and not math["busy"] and math["started"] >= 2
                and (fallback or (syntax["complete"] and math["drawn"] and any(math["painted"])))):
            break
        if time.monotonic() > limit:
            raise AssertionError((syntax, math))
        time.sleep(.03)
    d.record("render", fallback=fallback, code=code, diagram=diagram, math=math)
    d.check("intact source", code["intact"] and code["eligible"] and syntax["started"] > 0
            and diagram["intact"] and math["intact"])
    if fallback:
        copied = d.send("copy", NAME, "普通正文~正文结束")["copy"]
        d.check("readable fallback", not code["runs"] and diagram["source"] and diagram["reason"] == "failed"
                and math["source"] and not math["drawn"] and not math["inline"]
                and all(s in copied for s in (CODE, FLOW, INLINE, DISPLAY)), copied=copied)
        return
    d.check("Swift highlight", code["painted"] and code["runs"] == [[0, 3, 1], [8, 1, 4]])
    d.check("Mermaid drawing", diagram["chart"] and diagram["painted"] and not diagram["reason"])
    d.check("inline and display math", math["inline"] == 1 and math["painted"][0] and math["map"]
            and not math["source"] and math["drawn"] and math["reply"] > math["request"] > 0)


def window(output, fallback):
    with bench.workspace(output, relocated=not fallback) as tmp:
        d = bench.Driver(tmp, output)
        check_bundle.check(d.app, bench=True)
        if fallback:
            # Exercise Process.run failures without breaking the signature.
            for helper in check_bundle.HELPERS:
                (d.app / "Contents/Helpers" / helper).chmod(0o644)
            subprocess.run(["codesign", "--verify", "--strict", "--deep", d.app], check=True)
        before = snapshot(d.app)
        # A short tail makes the sample scrollable for the standard ready probe.
        sample = (f"普通正文与行内公式 ${INLINE}$。\n\n" + fence("swift", CODE)
                  + f"$${DISPLAY}$$\n\n" + fence("mermaid", FLOW) + "正文结束。\n\n" * 25)
        (d.data / NAME).write_text(sample)
        start = time.monotonic()
        try:
            rendering(d, fallback)
        finally:
            d.stop()
            d.record("window", app=d.app.name, digest=before[0], seconds=time.monotonic() - start)
            d.check("bundle contents and modes unchanged", before == snapshot(d.app))
        if d.failures:
            raise AssertionError(f"{d.failures} relocation checks failed")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--windows", action="store_true", help="run relocated and fallback Bench windows")
    args = parser.parse_args()
    if not __debug__:
        parser.error("requires Python assertions")
    if args.windows:
        with clean.result_dir("relocation") as output:
            window(output, fallback=False)
            window(output, fallback=True)
    else:
        release()
