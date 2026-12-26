"""Offline, synthetic records only. No dependency on a particular local archive."""
from contextlib import redirect_stderr, redirect_stdout
import gzip
import hashlib
import io
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Scripts"))
import clean
import resize_checks as checks
import resize_replay as replay


class ReplayTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.manifest = self.root / "SHA256SUMS"
        self.stages = dict(anchorOrigin=[[1, 0, 42, 10]],
                           livePaint=[[i, 0, 820 - i, 12] for i in range(8)],
                           liveRange=[[i, 0, 42, 43] for i in range(8)],
                           liveScrollRange=[[i + 0.15, 0, 2000, .7] for i in range(8)])
        self.log = dict(stages=self.stages, spans={"retained": [[3, 0, 750]]})
        self.rows = [dict(test="build", sha="1" * 64),
                     dict(test="route", result=dict(key="hold"), log=self.log)]

    def add(self, name, data=None):
        if data is None:
            data = b"\n".join(json.dumps(row).encode() for row in self.rows)
        if name.endswith(".gz"):
            data = gzip.compress(data)
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)
        with self.manifest.open("a") as f:
            print(hashlib.sha256(data).hexdigest(), name, file=f)
        return path

    def invoke(self, code, *args):
        output = io.StringIO()
        with redirect_stdout(output), redirect_stderr(output):
            try:
                status = replay.main(["--archive", str(self.root), *args])
            except SystemExit as exc:
                status = exc.code
        self.assertEqual(status, code, output.getvalue())
        return output.getvalue()

    def test_all_repeats_and_preview(self):
        self.rows.append(self.rows[1])
        self.add("a/raw.jsonl.gz")
        self.assertIn("绘制 16 次", self.invoke(0, "a", "--case", "hold"))
        with patch.object(replay, "diagnose", side_effect=AssertionError):
            for flag in ("--list", "--plan"):
                self.assertIn("未判定", self.invoke(0, "a", flag))
        for args in [("a", "--case", ""), ("a", "--case", "unknown"), ("a", "a"), ("../a",)]:
            self.invoke(2, *args)

    def test_evidence_required(self):
        path = self.add("a/raw.jsonl")
        path.write_bytes(b"edited")
        self.invoke(2, "a")
        self.add("b/raw.jsonl.gz")
        self.add("b/raw.jsonl")
        self.invoke(2, "b")
        self.add("c/raw.jsonl")
        (self.root / "c").rename(self.root / "other")
        (self.root / "c").symlink_to(self.root / "other")
        self.invoke(2, "c")
        self.add("d/raw.jsonl")
        self.add("d/raw.jsonl")
        self.invoke(2, "d")

    def test_hidden_failure_invalid_sample_and_ambiguous_build(self):
        self.rows.extend([dict(test="other", passed=False), dict(test="end", failedChecks=1)])
        self.add("a/raw.jsonl")
        self.assertIn("保留历史失败 other", self.invoke(1, "a", "--case", "hold"))
        self.rows.pop(2)
        self.add("b/raw.jsonl")
        self.invoke(1, "b")
        self.rows.append(dict(test="environment", executable="2" * 64))
        self.add("c/raw.jsonl")
        self.invoke(2, "c")
        del self.rows[2:]
        self.stages["livePaint"][0][0] = float("nan")
        self.add("d/raw.jsonl")
        self.invoke(2, "d")

    def test_environment_requires_one_final_end_and_build_stays_compatible(self):
        self.add("legacy/raw.jsonl")
        self.invoke(0, "legacy")
        self.rows[0] = dict(test="environment", executable="1" * 64)
        body = self.rows.copy()
        end = dict(test="end", failedChecks=0)
        for i, tail in enumerate([[], [end, end], [end, dict(test="more")],
                                  [dict(test="end", failedChecks=-1)], [dict(test="end", failedChecks=False)],
                                  [dict(test="end")], [body[0], end]]):
            self.rows = body + tail
            self.add(f"bad{i}/raw.jsonl")
            self.invoke(2, f"bad{i}")
        self.rows = body + [end]
        self.add("complete/raw.jsonl")
        self.invoke(0, "complete")

    def test_coverage_is_not_an_overall_verdict(self):
        self.rows[0] = dict(test="environment", executable="1" * 64)
        self.rows.extend([dict(test="release", passed=False), dict(test="end", failedChecks=1)])
        self.add("a/raw.jsonl")
        detail = self.invoke(1, "a")
        self.assertIn("绘制覆盖复核通过", detail)
        self.assertIn("保留历史失败 release", detail)
        self.assertNotIn("用例整体通过", detail)

    def test_coverage_and_unpaired_clock(self):
        self.assertEqual(checks.first_wrap(self.log)[0], [818, 2000, .7])
        self.stages["liveScrollRange"][3][0] += 1
        self.assertFalse(checks.first_wrap(self.log))
        self.assertTrue(checks.coverage(self.log)[0])
        self.stages["liveRange"][2][3] = 42
        self.add("a/raw.jsonl")
        self.assertIn("缺失 1", self.invoke(1, "a"))
        self.stages["liveRange"].pop(2)
        self.assertFalse(checks.coverage(self.log)[0])
        self.stages["livePaint"].pop()
        self.assertFalse(checks.coverage(self.log)[0])

    def test_partial_reversal_boundary_and_thumb(self):
        steps = [[i, 0, -125, 5000 - 125 * i] for i in range(10)]
        down = [[10, 3750, 10000, 700, 0, .6], [11, 3800, 10000, 700, 0, .58]]
        before = [0, 5000, 10001, 700]
        self.assertEqual(checks.reversal(before, [2, 0, 4751], steps, down), (True, True, -250))
        steps[3][3] += 2
        self.assertEqual(checks.reversal(before, [2, 0, 4752], steps, down), (False, False, -250))
        self.assertGreater(checks.thumb_back(down), 1)
        with self.assertRaises(AssertionError):
            checks.reversal(before, [2, 0, 4750], steps[:-1], down)

    def test_independent_image_samples(self):
        trace = dict(binary="f"*64, origin=100, trace=self.log)
        self.add("images/read/trace.json.gz", json.dumps(trace).encode())
        frames = [[102, 1, 806, 520, 10, 212, 250], [105, 1, 800, 490, 9, -1, -1]]
        self.add("images/read/composite.json", json.dumps(frames).encode())
        output = self.invoke(0, "images")
        self.assertIn("212–250px", output)
        self.assertIn("不可辨", output)
        self.assertIn("绘制 0 次", output)

    def test_verified_local_failed_result_is_never_green(self):
        with patch.object(clean, "OUT", self.root), patch.object(replay, "OUT", self.root):
            with self.assertRaises(AssertionError), clean.result_dir("live-resize") as result:
                (result / "raw.jsonl").write_text("\n".join(map(json.dumps, self.rows)))
                raise AssertionError("interrupted")
            with redirect_stdout(io.StringIO()):
                self.assertEqual(replay.main(["--local", "live-resize.failed"]), 1)
            (self.root / "tests/live-resize.failed/raw.jsonl").write_text("changed")
            with self.assertRaises(ValueError):
                replay.local("live-resize.failed")


class RangeTests(unittest.TestCase):
    def test_physical_extent_and_scroller_are_sampled_together(self):
        row = [1, 500, 200, 0, 1200, 1600, .5, 1/6]
        stages = dict(liveGeometry=[row], livePaint=[[1, 0, 760, 500]])
        self.assertTrue(checks.scroll_range(dict(stages=stages))[0])
        for index, value in [(3, -15), (4, 1250), (5, 1199), (6, .6), (7, .2)]:
            changed = row.copy()
            changed[index] = value
            stages["liveGeometry"] = [changed]
            self.assertFalse(checks.scroll_range(dict(stages=stages))[0])
        stages["liveGeometry"] = []
        self.assertFalse(checks.scroll_range(dict(stages=stages))[0])
