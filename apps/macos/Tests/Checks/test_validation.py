"""Exercise selection, grouping and failure publication without running any app."""
from contextlib import redirect_stderr, redirect_stdout, nullcontext
import hashlib
import io
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import Mock, patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Scripts"))
if sys.platform == "darwin":
    import bench
    import clean
    import followup
    import live_resize
    import scroll
    import validation as v


@unittest.skipUnless(sys.platform == "darwin", "macOS Bench")
class SelectTests(unittest.TestCase):
    def setUp(self):
        self.output = io.StringIO()
        for context in (redirect_stderr(self.output), redirect_stdout(self.output),
                        patch.dict(os.environ, GLANCY_BENCH_DRAG="1"),
                        patch.object(followup, "result_dir", side_effect=AssertionError("unexpected group")),
                        patch.object(clean, "result_dir", side_effect=AssertionError("unexpected output"))):
            context.__enter__()
            self.addCleanup(context.__exit__, None, None, None)

    def plan(self, *args):
        with patch.object(v, "execute") as execute:
            if args and args[0] == "live-resize":
                followup.main(args)
            else:
                scroll.main(args)
            execute.assert_called_once()
            return execute.call_args.args[0]

    def test_original_scroll_order_and_optional_controls(self):
        default = self.plan()
        self.assertEqual(default.group, "scroll")
        self.assertEqual(default.names, """
            boundary-listing boundary-long-run boundary-wide-run boundary-paragraphs
            drag-tables rewrap-charts first-tables first-diagrams late-chart
            nav-wide nav-narrow nav-idle nav-diagrams nav-short nav-short-diagrams
            delayed-before delayed-before-cancel delayed-target delayed-target-cancel
            reread reread-sidebar idle reverse drag""".split())
        full = self.plan("--controls")
        self.assertEqual(full.names, default.names + ["control-" + key for key in
                         ("plain", "no-tables", "no-charts", "tables", "diagrams", "standard", "longer", "periodic")])
        self.assertEqual(self.plan("--level", "L3", "--controls").names, full.names)
        self.assertEqual(self.plan("--case", "control-plain").group, "scroll-selected")

    def test_live_order_and_selected_action(self):
        plan = self.plan("live-resize")
        self.assertEqual(plan.group, "live-resize")
        self.assertEqual(plan.names, ["horizontal", "marked-end", "plain-end", "direct-reread",
                                      "partial-hold", "partial-split"])
        self.assertEqual(plan.names, self.plan("live-resize", "--level", "L3").names)
        selected = self.plan("live-resize", "--case", "partial-split", "--case", "partial-hold")
        self.assertEqual(selected.group, "live-resize-selected")
        with patch.object(live_resize, "partial_reread") as reread:
            for case in selected.cases:
                case.run(Mock(tmp=Path("/unused")))
            self.assertEqual([call.args[-1] for call in reread.call_args_list],
                             [("roundtrip",), ("narrow", "restore")])
            self.assertTrue(all(not call.kwargs["late"] for call in reread.call_args_list))
            self.plan("live-resize", "--case", "partial-late").cases[0].run(Mock(tmp=Path("/unused")))
            self.assertEqual(reread.call_args.args[-1], ("narrow", "restore"))
            self.assertTrue(reread.call_args.kwargs["late"])

    def test_tiers_and_repeated_case_selection(self):
        for prefix, expected in [((), "reread"), (("live-resize",), "wrap-boundary")]:
            daily = self.plan(*prefix, "--level", "L1")
            candidate = self.plan(*prefix, "--level", "L2")
            self.assertEqual(daily.names, [expected])
            self.assertIn(expected, candidate.names)
            self.assertEqual(daily.group, candidate.group)
            self.assertTrue(daily.group.endswith("-selected"))
        plan = self.plan("--case", "reverse", "--case", "nav-idle")
        self.assertEqual(plan.names, ["nav-idle", "reverse"])
        self.assertEqual(plan.omitted, [name for name in self.plan("--controls").names if name not in plan.names])
        self.assertEqual(plan.cases[0].run.keywords["idle"], 3)
        self.assertEqual(plan.cases[1].run.keywords["actions"], ["flick", "reverse"])

    def test_invalid_and_preview_never_prepare(self):
        os.environ.pop("GLANCY_BENCH_DRAG")
        for main, prefix in [(scroll.main, []), (followup.main, ["live-resize"])]:
            for args, status in [
                (["--list"], 0), (["--plan"], 0), (["--level", "L1", "--plan"], 0),
                (["--case", ""], 2), (["--case", "typo"], 2), (["--level", "L0"], 2),
                (["--reuse"], 2), (["--case", "drag", "--case", "drag"], 2),
                (["--level", "L1", "--case", "drag"], 2),
            ]:
                with self.assertRaises(SystemExit) as exc:
                    main(prefix + args)
                self.assertEqual(exc.exception.code, status)
        for main, args in [(followup.main, ["live-resize"]), (followup.main, ["find", "--plan"]),
                           (scroll.main, ["--controls", "--case", "reread"])]:
            with self.assertRaises(SystemExit) as exc:
                main(args)
            self.assertEqual(exc.exception.code, 2)

    def test_fingerprint_changes_with_code_environment_and_input(self):
        with tempfile.TemporaryDirectory() as temp, patch.object(v, "info", return_value="fixture"):
            base = Path(temp)
            root = base / "apps/macos"
            for folder in ("out/Glancy.app", "out/GlancyBench.app", "Scripts", "fixtures"):
                (root / folder).mkdir(parents=True)
                (root / folder / "data").write_text("original")
            (base / "docs/design/samples").mkdir(parents=True)
            (base / "docs/Glancy_架构设计.md").write_text("sample")
            plan = self.plan("--case", "reread")
            with patch.object(v, "ROOT", root):
                first = v.identity(plan)
                self.assertTrue(first)
                for file in base.rglob("*"):
                    if file.is_file():
                        old = file.read_bytes()
                        file.write_bytes(b"changed")
                        self.assertNotEqual(v.identity(plan), first)
                        file.write_bytes(old)
                with patch.dict(os.environ, GLANCY_SCROLL="test-width"):
                    self.assertNotEqual(v.identity(plan), first)
                self.assertEqual(v.identity(plan), first)
                (root / "Scripts/link").symlink_to(root / "Scripts/data")
                self.assertIsNone(v.identity(plan))

    def test_sender_failure_is_not_success(self):
        for code in (2, 3, 4):
            with self.assertRaises(v.Blocked):
                live_resize.check_drag(Mock(returncode=code))
        with self.assertRaises(live_resize.subprocess.CalledProcessError):
            live_resize.check_drag(Mock(returncode=-9))

    def test_drag_focus_loss_with_synthetic_events(self):
        # Compile out all WindowServer access. Run the actual main-loop scheduler.
        source = (bench.ROOT / "Scripts/BenchResize.swift").read_text()
        checks = """
let start = CGPoint(x: 5, y: 6), now = CGPoint(x: 14, y: 17)
let steps: [DragStep] = [(.mouseMoved, start, 0.001), (.leftMouseDown, start, 0.001),
                         (.leftMouseDragged, start, 0.005), (.leftMouseUp, start, 0),
                         (.mouseMoved, .zero, 0)]
// Lose focus before each step, finish normally, or cancel asynchronously mid-drag.
for stop in 0...6 {
    var events: [CGEventType] = []
    var points: [CGPoint] = []
    var drag: Drag!
    drag = Drag(steps, allowed: { _ in events.count != stop }, pointer: { now }) { type, point in
        events.append(type)
        points.append(point)
        if type == .leftMouseDragged && stop == 6 {
            RunLoop.main.perform { drag.cancel(); drag.cancel() }
        }
    }
    precondition(drag.run() == (stop == 5))
    let cut = stop == 6 ? 3 : stop
    var expected = steps.prefix(cut).map { $0.type }
    if cut == 2 || cut == 3 {
        expected.append(.leftMouseUp)
        precondition(points.last == now)
    }
    precondition(events == expected)
    drag = nil
}
"""
        subprocess.run(["swift", "-module-cache-path", bench.ROOT / ".build/modules",
                        "-D", "BENCH_RESIZE_TEST", "-"], text=True, input=source + checks,
                       env=dict(os.environ, GLANCY_BENCH_DRAG="0"), check=True, timeout=30)

    def test_non_resize_artifacts_and_end_preserved(self):
        with tempfile.TemporaryDirectory() as temp, patch.object(followup, "info", return_value="power"):
            d = Mock(tmp=Path(temp), output=Path(temp)/"archive", failures=3)
            d.output.mkdir()
            (d.tmp/"app.log").write_text("evidence")
            followup.finish(d)
            self.assertEqual((d.output/"app.log").read_text(), "evidence")
            d.record.assert_called_once_with("end", power="power", failedChecks=3)


@unittest.skipUnless(sys.platform == "darwin", "macOS Bench")
class StagingTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        base = Path(temp.name)
        self.root = base / "apps/macos"
        self.out = self.root / "out"
        self.app = self.out / "GlancyBench.app"
        self.binary = self.app / "Contents/MacOS/Glancy"
        self.fixture = self.root / "fixtures/sample.md"
        self.docs = base / "docs"
        for path in (self.binary, self.fixture, self.out/"Glancy.app/data", self.root/"Scripts/test.py",
                     self.docs/"Glancy_架构设计.md", self.docs/"design/samples"/scroll.NAME):
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(b"original")
        self.tmp = base / "workspace"
        self.tmp.mkdir()
        self.plan = v.Plan("scroll-selected", [v.Case("reread", 1, "test", lambda d: d.check("ok", True))], [])
        for context in (patch.object(clean, "OUT", self.out), patch.object(v, "ROOT", self.root),
                        patch.object(bench, "ROOT", self.root), patch.object(bench, "APP", self.app),
                        patch.object(scroll, "APP", self.app, create=True),
                        patch.object(followup, "APP", self.app, create=True),
                        patch.object(scroll, "DOCS", self.docs), patch.object(v, "info", return_value="fixture"),
                        patch.object(followup, "info", return_value="fixture"),
                        patch.object(v, "workspace", return_value=nullcontext(self.tmp)),
                        patch.object(bench.sp, "run", side_effect=self.after_copy),
                        patch.object(bench, "bench_copy", side_effect=lambda tmp: shutil.copytree(self.app, tmp/self.app.name)),
                        redirect_stdout(io.StringIO()), redirect_stderr(io.StringIO())):
            context.__enter__()
            self.addCleanup(context.__exit__, None, None, None)
        self.change = None

    def after_copy(self, *args, **kwargs):
        if self.change:
            self.change.write_bytes(b"replacement")

    def run_case(self, prepare):
        v.execute(self.plan, prepare, lambda d: None)
        folder = self.out / "tests/scroll-selected"
        self.rows = list(map(json.loads, (folder / "raw.jsonl").read_text().splitlines()))
        return json.loads((folder / "validation.json").read_text())

    def test_replaced_bundle_recorded_from_private_copy(self):
        self.change = self.binary
        summary = self.run_case(lambda d: (followup.environment(d), scroll.samples(d)))
        original = hashlib.sha256(b"original").hexdigest()
        self.assertEqual(self.rows[0]["executable"], original)
        self.assertEqual(self.rows[1]["binary"], original)
        self.assertEqual(summary["staged"]["bench"], v.digest(self.tmp / self.app.name))
        self.assertNotEqual(summary["staged"]["bench"], v.digest(self.app))
        self.assertIsNone(summary["identity"])
        with self.assertRaises(SystemExit) as result:
            scroll.main(["--case", "reread", "--reuse"])
        self.assertEqual(result.exception.code, 2)

    def test_input_changes_after_staging(self):
        def prepare(d):
            self.fixture.write_bytes(b"replaced")
            followup.environment(d)
        summary = self.run_case(prepare)
        self.assertEqual(self.rows[0]["samples"]["sample.md"][2], hashlib.sha256(b"original").hexdigest())
        self.assertIsNone(summary["identity"])

    def test_only_staged_input_differs(self):
        self.change = self.fixture

        def prepare(d):
            self.fixture.write_bytes(b"original")
            followup.environment(d)

        summary = self.run_case(prepare)
        self.assertNotEqual(summary["staged"]["fixtures"], v.digest(self.fixture.parent))
        self.assertIsNone(summary["identity"])

    def test_temporary_sample_swap_during_prepare(self):
        source = self.docs / "design/samples" / scroll.NAME

        def prepare(d):
            source.write_bytes(b"other")
            scroll.samples(d)
            source.write_bytes(b"original")

        self.assertIsNone(self.run_case(prepare)["identity"])

    def test_stable_inputs_allow_reuse_despite_generated_samples(self):
        summary = self.run_case(scroll.samples)
        self.assertIsNotNone(summary["identity"])
        self.assertEqual(summary["identity"], v.identity(self.plan))


@unittest.skipUnless(sys.platform == "darwin", "macOS Bench")
class ResultsTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.path = Path(temp.name)
        self.root = self.path / "out/tests"
        self.key = {"bench": "1"*64, "release": "2"*64}
        self.messages = io.StringIO()

        def fake_init(d, tmp, output):
            d.tmp, d.output, d.pid, d.failures = tmp, output, None, 0

        for context in (redirect_stdout(self.messages), redirect_stderr(self.messages),
                        patch.object(clean, "OUT", self.path / "out"),
                        patch.object(v, "workspace", side_effect=lambda _: nullcontext(self.path)),
                        patch.object(bench.Driver, "__init__", fake_init),
                        patch.object(bench.Driver, "launch", return_value={}),
                        patch.object(v, "file_inputs", return_value=self.key),
                        patch.object(v, "identity", return_value=self.key)):
            context.__enter__()
            self.addCleanup(context.__exit__, None, None, None)

    def execute(self, *callbacks, prepare=lambda d: None, group="scroll-selected"):
        cases = [v.Case(name, 1, "stub", callback)
                 for name, callback in zip(["reread", "reverse", "drag"], callbacks)]
        v.execute(v.Plan(group, cases, []), prepare, lambda d: None)

    def test_target_isolated_foreground_and_verified_reuse(self):
        def trace(d):
            d.launch("stub", foreground=True)
            top, bottom = [0, 0, 900, 400], [1, 500, 900, 400]
            for pair in ((top, bottom), (bottom, top), (top, bottom)):
                d.record("trace", frames=pair)
            d.check("ok", True)
        self.execute(trace, group="scroll")
        full = (self.root / "scroll/raw.jsonl").read_bytes()
        self.execute(trace)
        ok, summary = v.latest(self.root, "scroll-selected")
        self.assertTrue(ok)
        self.assertEqual(summary["opens"], 1)
        self.assertEqual(summary["trips"], 1)
        self.assertTrue(0 < summary["foreground"] <= summary["wall"])
        self.assertEqual((self.root / "scroll/raw.jsonl").read_bytes(), full)
        with patch.object(v, "execute", side_effect=AssertionError):
            with self.assertRaises(SystemExit) as result:
                scroll.main(["--case", "reread", "--reuse"])
            self.assertEqual(result.exception.code, 0)
            self.assertIn("复用历史", self.messages.getvalue())
            with self.assertRaises(SystemExit) as result:
                scroll.main(["--case", "reverse", "--reuse"])
            self.assertEqual(result.exception.code, 2)
            with patch.object(v, "identity", return_value=dict(self.key, release="3"*64)):
                with self.assertRaises(SystemExit) as result:
                    scroll.main(["--case", "reread", "--reuse"])
                self.assertEqual(result.exception.code, 2)
        (self.root / "scroll-selected/raw.jsonl").write_text("edited")
        with self.assertRaises(ValueError):
            v.latest(self.root, "scroll-selected")

    def test_sidecar_preserves_original_stream_and_cleanup_scope(self):
        def capture(d):
            d.record("environment", executable="0"*64)
            d.record("end", failedChecks=0)
        self.execute(capture, group="live-resize-selected")
        folder = self.root / "live-resize-selected"
        rows = list(map(json.loads, (folder/"raw.jsonl").read_text().splitlines()))
        self.assertEqual([row["test"] for row in rows], ["environment", "end"])
        self.assertIn("validation.json", clean.verified(folder, "passed"))
        self.assertTrue(clean.clear(folder, False))
        other = self.root / "hot"
        other.mkdir()
        (other / "validation.json").write_text("{}")
        self.assertIsNone(clean.inventory(other))
        (folder / "validation.json").write_text("{}")
        self.assertFalse(clean.clear(folder, False))
        with self.assertRaises(ValueError):
            v.latest(self.root, "live-resize-selected")

    def test_last_success_does_not_mask_failure(self):
        self.execute(lambda d: d.check("old", True))
        with self.assertRaises(SystemExit):
            self.execute(lambda d: d.check("first", False), lambda d: d.check("second", True))
        ok, result = v.latest(self.root, "scroll-selected")
        self.assertFalse(ok)
        self.assertEqual([r["status"] for r in result["cases"]], ["failed", "passed"])
        self.assertTrue(clean.verified(self.root/"scroll-selected", "passed"))
        self.assertTrue(clean.verified(self.root/"scroll-selected.failed", "failed"))
        with self.assertRaises(SystemExit) as exc:
            scroll.main(["--case", "reread", "--reuse"])
        self.assertEqual(exc.exception.code, 2)

    def test_cleaning_failure_cannot_revive_old_pass(self):
        def reuse_status():
            with self.assertRaises(SystemExit) as result:
                scroll.main(["--case", "reread", "--reuse"])
            return result.exception.code

        self.execute(lambda d: d.check("same", True))
        self.assertEqual(reuse_status(), 0)
        saved = self.root / "scroll-selected"
        original = clean.verified(saved, "passed")
        with self.assertRaises(SystemExit):
            self.execute(lambda d: d.check("same", False))
        self.assertEqual(reuse_status(), 2)
        with clean.locked() as root:
            self.assertTrue(clean.clear(root / "scroll-selected.failed", True, include_failed=True))
        self.assertEqual(clean.verified(saved, "passed"), original)
        self.assertEqual(reuse_status(), 2)
        self.execute(lambda d: d.check("same", True))
        self.assertEqual(reuse_status(), 0)

    def test_clearing_older_failure_keeps_newer_success(self):
        with self.assertRaises(SystemExit):
            self.execute(lambda d: d.check("same", False))
        self.execute(lambda d: d.check("same", True))
        with clean.locked() as root:
            self.assertTrue(clean.clear(root / "scroll-selected.failed", True, include_failed=True))
        with self.assertRaises(SystemExit) as result:
            scroll.main(["--case", "reread", "--reuse"])
        self.assertEqual(result.exception.code, 0)
        saved = self.root / "scroll-selected"
        self.assertTrue(clean.clear(saved, False))
        self.assertTrue(clean.reusable(saved))
        self.assertTrue(clean.clear(saved, True))
        self.assertFalse(clean.reuse_receipt(saved).exists())

    def test_reuse_receipt_never_follows_links(self):
        self.execute(lambda d: d.check("same", True))
        saved = self.root / "scroll-selected"
        receipt = clean.reuse_receipt(saved)
        other = self.root / "unrelated"
        receipt.rename(other)
        receipt.symlink_to(other)
        self.assertFalse(clean.reusable(saved))
        with self.assertRaises(SystemExit):
            self.execute(lambda d: self.fail("unexpected run"))
        self.assertTrue(other.is_file())
        self.assertTrue(receipt.is_symlink())

    def test_setup_and_abort_stop_dependents(self):
        skipped = Mock()
        for exc, first in [(v.Blocked("foreground lost"), "blocked"), (AssertionError("bad"), "failed")]:
            with self.assertRaises((SystemExit, AssertionError)):
                self.execute(Mock(side_effect=exc), skipped)
            ok, summary = v.latest(self.root, "scroll-selected")
            self.assertFalse(ok)
            self.assertEqual(summary["status"], first)
            self.assertEqual([c["status"] for c in summary["cases"]], [first, "skipped"])
        with patch.object(v, "workspace", side_effect=OSError("no workspace")), self.assertRaises(OSError):
            self.execute(skipped)
        ok, result = v.latest(self.root, "scroll-selected")
        self.assertFalse(ok)
        self.assertEqual(result["status"], "blocked")
        self.assertEqual(result["cases"][0]["status"], "skipped")
        skipped.assert_not_called()


if __name__ == "__main__":
    unittest.main()
