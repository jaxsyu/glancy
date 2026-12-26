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


class ReadingLegTests(unittest.TestCase):
    def test_release_can_move_a_consistent_thumb_before_any_input(self):
        # The document origin changes at the same heading. Both scrollers
        # report correct fractions, but only one preserves the nearby end.
        log = dict(stages=dict(liveGeometry=[[2, 9700, 200, 0, 10000, 10001, 9700 / 9800, .02]]),
                   spans=dict(dragBegin=[[1]], resizeFinish=[[3, 1]]),
                   frames=[[4, 11700, 12001, 200, 200 / 12000, 11700 / 11800, 0]])
        self.assertTrue(checks.release_tail(log)[0])
        opening = [0, 0, 8000, 200, .025, 0, 0]
        self.assertTrue(checks.release_tail(dict(log, frames=[opening, *log["frames"]]))[0])
        self.assertFalse(checks.release_tail(dict(log, frames=log["frames"] * 2))[0])
        log["frames"][0][4:6] = [200 / 20000, 11700 / 19800]
        holds, detail = checks.release_tail(log)
        self.assertFalse(holds)
        self.assertEqual((detail["before"], detail["after"]), (100, 8100))
        log["frames"][0][4:6] = [200 / 12000, 11700 / 11800]
        for index, value in [(0, 2), (3, 100), (4, 0), (5, 1), (6, 1)]:
            frame = log["frames"][0].copy()
            frame[index] = value
            self.assertFalse(checks.release_tail(dict(log, frames=[frame]))[0])
        self.assertFalse(checks.release_tail(dict(log, frames=[]))[0])

    def test_mixed_height_hole_and_return_over_the_same_blocks(self):
        # The table at 37 and ordinary paragraphs on either side all fit
        # between consecutive viewport ranges, even with a small clip step.
        up = [(62, 100), (12, 27), (0, 18)]
        down = [(0, 18), (12, 37), (37, 39), (38, 65), (62, 100)]
        self.assertEqual(checks.viewport_gaps(up), [(27, 62)])
        self.assertEqual(checks.viewport_gaps(down), [])
        self.assertEqual(checks.viewport_gaps(down[::-1]), [])
        self.assertEqual(checks.viewport_gaps([(20, 50), (25, 30), (4, 20)]), [])
        for bad in [up[:2], [up[0], (-1, -1), up[-1]], [up[0], (15, 15), up[-1]]]:
            with self.assertRaises(ValueError):
                checks.viewport_gaps(bad)

    def test_attachment_at_start_does_not_need_another_entry(self):
        changes = [(1, 95, 1, 1), (2, 55, 3, 1), (3, 55, 0, 0), (5, 95, 1, 2),
                   (6, 37, 1, 1), (7, 37, 1, -1), (8, 9, 3, 1)]
        self.assertEqual(checks.visible_attachments(changes, 4, 7), {95, 37})
        self.assertEqual(checks.visible_attachments(changes, 5, 8), {37, 9})
        with self.assertRaises(ValueError):
            checks.visible_attachments(changes[::-1], 1, 9)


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

    def tables(self):
        # Only [10, 40) was traversed. One scan exposes two tables in
        # ascending order during an upward gesture. Repeats count once.
        approach = dict(originNS=9, stages=dict(visible=[[1, 0, k, 60] for k in (3, 10, 20, 30, 40)]))
        samples = [(10, 300, 40, 1, 100), (20, 200, 30, 2, 100), (30, 100, 10, 4, 0),
                   (40, 100, 10, 1, -200), (50, 300, 40, 4, 0)]
        log = self.log
        log["originNS"] = 9
        log["frames"] = [[t, y, 2000, 500, .25, y/1500, phase] for t, y, _, phase, _ in samples]
        log["spans"]["input"] = [[t, 0, dy] for t, _, _, _, dy in samples]
        log["spans"].update(dragBegin=[[-1, 0, 12]], dragEnd=[[9, 0, 300]])
        self.stages.update(dragAnchor=[[-1, 0, 5, 15]],
                           liveRange=[[i, 0, 40, 43] for i in range(8)],
                           anchorOrigin=[[6.5, 0, 40, 27], [8, 0, 40, 315]],
                           liveAligned=[[6.6, 0, 813, 12], [8.5, 0, 813, 300]])
        self.stages["visibleStart"] = [[t, 0, offset, y] for t, y, offset, _, _ in samples]
        self.stages["visible"] = [[t, 0, k, 60] for t, k in
                                  [(8, 20), (12, 30), (13, 30), (21, 10), (22, 20),
                                   (42, 10), (43, 20), (44, 30)]]
        return approach, log

    def test_handoff_keeps_the_prefix_before_the_first_wheel_sample(self):
        approach, log = self.tables()
        for row in self.stages["liveRange"]:
            row[2:4] = [868, 903]
        for row in self.stages["anchorOrigin"]:
            row[2] = 868
        for row, offset in zip(self.stages["visibleStart"], [824, 800, 0, 0, 868]):
            row[2] = offset
        approach["stages"]["visible"] = [[1, 0, i*11, 60] for i in range(79)]
        self.stages["visible"] = [[t, 0, i*11, 60] for t in (12, 42) for i in range(75)]
        ok, detail = checks.table_continuity(approach, log)
        self.assertFalse(ok)
        self.assertEqual([detail[k] for k in ("before", "up", "reread")], [75]*3)
        self.assertEqual(detail["interval"], "通过")
        self.assertEqual(detail["handoff"]["status"], "跳位")

    def test_handoff_allows_rebased_origin_but_not_relative_motion(self):
        approach, log = self.tables()
        self.assertTrue(checks.table_continuity(approach, log)[0])
        self.stages["anchorOrigin"][-1][3] -= 25
        self.assertFalse(checks.table_continuity(approach, log)[0])
        self.stages["anchorOrigin"][-1][3] += 25
        log["spans"]["dragEnd"][0][2] -= 25
        self.assertFalse(checks.table_continuity(approach, log)[0])

    def test_handoff_does_not_charge_later_input_to_the_last_paint(self):
        approach, log = self.tables()
        log["spans"]["dragEnd"] = [[11, 0, 200]]
        self.assertTrue(checks.table_continuity(approach, log)[0])
        log["spans"]["dragEnd"][0][2] = 100
        self.assertFalse(checks.table_continuity(approach, log)[0])
        log["spans"]["dragEnd"][0][2] = 200
        self.stages["visibleStart"][0][2] = 41
        self.assertFalse(checks.table_continuity(approach, log)[0])

    def test_delayed_step_preserves_handoff_verdict_and_still_fails(self):
        approach, log = self.tables()
        log["frames"][1][1] = self.stages["visibleStart"][1][3] = 300
        self.stages["visibleStart"][1][2] = 40
        ok, detail = checks.table_continuity(approach, log)
        self.assertFalse(ok)
        self.assertEqual(detail["handoff"]["status"], "通过")
        self.assertIn("位移超出输入", detail["reason"])

    def test_handoff_uses_real_bottom_and_rejects_ambiguous_rewrap(self):
        approach, log = self.tables()
        log["frames"][0][4:6] = [500/800, 1]
        self.stages["anchorOrigin"][-1][3] += 35
        self.assertTrue(checks.table_continuity(approach, log)[0])
        for field, value in ((2, 765), (3, float("nan")), (0, 6.1)):
            row = self.stages["liveAligned"][-1]
            old, row[field] = row[field], value
            self.assertEqual(checks.table_continuity(approach, log)[1]["status"], "证据不足")
            row[field] = old

    def test_handoff_missing_evidence_does_not_erase_interval_gaps(self):
        approach, log = self.tables()
        for name in ("liveAligned", "livePaint", "anchorOrigin", "liveRange", "dragAnchor"):
            with self.subTest(name):
                with patch.dict(self.stages, {name: []}):
                    ok, detail = checks.table_continuity(approach, log)
                self.assertFalse(ok)
                self.assertEqual(detail["status"], "证据不足")
                self.assertEqual(detail["interval"], "通过")
        self.stages["liveRange"].pop()
        del self.stages["visible"][4]
        ok, detail = checks.table_continuity(approach, log)
        self.assertFalse(ok)
        self.assertEqual(detail["status"], "缺口")
        self.assertEqual(detail["handoff"]["status"], "证据不足")

    def test_first_ascent_replay_keeps_drag_result_and_excludes_later_repair(self):
        approach, log = self.tables()
        self.rows[1:] = [dict(test="approach", log=approach), dict(test="directReread", log=log)]
        self.add("ok/raw.jsonl")
        self.assertIn("上滑表格通过", self.invoke(0, "ok"))
        del self.stages["visible"][4]
        self.add("gap/raw.jsonl")
        output = self.invoke(1, "gap")
        self.assertIn("绘制覆盖复核通过", output)
        self.assertIn("上滑表格缺口", output)
        self.assertIn('"missing": [20]', output)
        approach["originNS"] += 1
        self.add("other/raw.jsonl")
        self.assertIn("证据不足", self.invoke(1, "other"))

    def test_thumb_residual_distinguishes_a_shorter_range_from_forward_motion(self):
        # Two paths end at the same clip origin. Only the first sheds a
        # large provisional range when its last line becomes visible.
        end = [2, 9000, 10000, 1000, .1, 1]
        shortened = [1, 8900, 11000, 1000, 1/11, .89]
        steady = [1, 8900, 10000, 1000, .1, 8900/9000]
        self.assertAlmostEqual(checks.thumb_residual(shortened, end), .11 - 100/9000)
        self.assertAlmostEqual(checks.thumb_residual(steady, end), 0)
        self.assertAlmostEqual(checks.thumb_residual(end, steady), 0)

    def test_thumb_motion_uses_scroller_range_independently_of_view_height(self):
        approach, log = self.tables()
        log["frames"][0][2] *= 2
        self.assertEqual(checks.table_continuity(approach, log)[1]["maxThumbResidualPP"], 0)
        log["frames"][0][5] += .5
        ok, result = checks.table_continuity(approach, log)
        self.assertTrue(ok)
        self.assertEqual(result["maxThumbResidualPP"], 50)

    def test_arrival_uses_window_and_callback_boundaries_only(self):
        approach, log = self.tables()
        spans = log["spans"]
        spans["dragEnd"] = [[9, 0, 300]]
        self.assertIsNone(checks.table_continuity(approach, log)[1]["arrival"])
        spans["windowWheelBegin"] = [[11, 0, 100], [41, 0, -200]]
        for end in (14, 12, 10.5):
            spans["resizeFinish"] = [[end, 2, 300]]
            ok, result = checks.table_continuity(approach, log)
            self.assertTrue(ok)
            self.assertEqual(result["arrival"], dict(fromEntryMS=13-end, fromExitMS=11-end))

    def test_short_ascent_stops_at_lift_and_respects_logical_order(self):
        approach, log = self.tables()
        self.assertTrue(checks.table_continuity(approach, log, short=True)[0])
        for rows in (log["frames"], log["spans"]["input"], self.stages["visibleStart"]):
            del rows[3:]
        del self.stages["visible"][5:]
        self.rows[1:] = [dict(test="shortReread", approach=approach, log=log)]
        self.add("short/raw.jsonl")
        self.assertIn("上滑表格通过", self.invoke(0, "short"))
        self.assertFalse(checks.table_continuity(approach, log)[0])
        self.stages["visible"] = [[11, 0, 10, 60], [21, 0, 20, 60], [22, 0, 30, 60]]
        self.assertEqual(checks.table_continuity(approach, log, short=True)[1]["status"], "逆序")

    def test_unusable_ascent_is_neither_a_gap_nor_a_pass(self):
        approach, log = self.tables()
        for key, group, name, value in [
            ("溢出", approach["stages"], "overflow", [[100]]),
            ("样本", self.stages, "visible", []),
            ("采样", self.stages, "visibleStart", []),
            ("相位", log["frames"][1], 6, 11),
            ("结束", log["spans"]["input"][2], 2, 1),
            ("视口", self.stages["visibleStart"][2], 2, -1),
            ("无效", self.stages["visibleStart"][1], 0, 9),
            ("滑块", log["frames"][0], 4, 1),
            ("跳转", log["spans"]["input"][0], 2, 10),
            ("跨屏", log["spans"]["input"][0], 2, 500),
            ("反向", log["spans"]["input"][1], 2, -100),
            ("高度", approach["stages"]["visible"][1], 3, 80),
        ]:
            with self.subTest(key):
                old = group[name] if name != "overflow" else []
                group[name] = value
                ok, detail = checks.table_continuity(approach, log)
                group[name] = old
                self.assertFalse(ok)
                self.assertEqual(detail["status"], "证据不足")
                self.assertIn(key, detail["reason"])

    def test_no_motion_does_not_prove_any_coverage(self):
        approach, log = self.tables()
        for i in (1, 2):
            log["frames"][i][1] = self.stages["visibleStart"][i][3] = 300
        for last in (10, 40):
            self.stages["visibleStart"][1][2] = self.stages["visibleStart"][2][2] = last
            ok, detail = checks.table_continuity(approach, log, short=True)
            self.assertFalse(ok)
            self.assertEqual(detail["status"], "证据不足")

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
