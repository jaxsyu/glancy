"""Test the offline trace format with numbers only. No keyboard or scroll events."""
from pathlib import Path
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import Mock, patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Scripts"))
if sys.platform == "darwin":
    import trackpad


def row(t, phase=4, momentum=0, age=2, body=True, precise=True):
    return [t, t + age, t + age + 4, 1.2, phase, momentum, precise, 0, -7, body]


@unittest.skipUnless(sys.platform == "darwin", "macOS Bench capture")
class TrackpadTests(unittest.TestCase):
    def test_p04_copies_only_verified_fixture(self):
        with tempfile.TemporaryDirectory() as tmp, patch.object(trackpad, "ROOT", Path(tmp)):
            source = Path(tmp) / trackpad.P04
            source.parent.mkdir(parents=True)
            source.write_text("# 相同标题\n\n" * 4)
            driver = SimpleNamespace(data=Path(tmp) / "copy")
            driver.data.mkdir()
            with self.assertRaises(ValueError):
                trackpad.stage(driver, "p04")
            self.assertFalse(list(driver.data.iterdir()))
            with patch.object(trackpad, "P04_SHA256", trackpad.digest(source)):
                doc = trackpad.stage(driver, "p04")
                self.assertEqual(doc.read_bytes(), source.read_bytes())
                self.assertFalse(doc.samefile(source))
                self.assertEqual(list(driver.data.iterdir()), [doc])

    def test_intervals_split_direct_momentum_and_gestures(self):
        rows = [row(15, 1), row(25, age=5), row(32, 8), row(75, 0, 1), row(91, 0, 4),
                row(107, 0, 8), row(300, 1), row(314, body=False), row(321, precise=False), row(375)]
        result = trackpad.summarize(dict(inputs=rows, markers=[], spans={}))
        self.assertEqual(result["direct"]["count"], 5)
        self.assertEqual(result["momentum"]["count"], 3)
        self.assertEqual(result["direct"]["native"][-1], 10)
        self.assertEqual(result["direct"]["delivery"][-1], 13)
        self.assertEqual(result["direct"]["cpu"][-1], 1.2)
        self.assertEqual(result["direct"]["handling"][-1], 4)
        self.assertEqual(result["momentum"]["delivery"][-1], 16)

    def test_process_and_window_intervals_are_separate(self):
        wheels = [[2, 3, 1, 0, 1, 0, -1], [4, 7, 2, 0, 1, 0, -8],
                  [19, 20, 0, 1, 1, 0, -10], [26, 31, 0, 2, 1, 0, -7]]
        result = trackpad.summarize(dict(inputs=[row(2, 1)], markers=[], spans={}, quartz=wheels))
        self.assertEqual(result["quartzDirect"], dict(count=2, native=[2, 2, 2]))
        self.assertEqual(result["quartzMomentum"], dict(count=2, native=[7, 7, 7]))
        self.assertEqual(result["momentum"]["handling"], [])

    def test_marker_uses_key_timestamp_and_overlapping_spans(self):
        trace = dict(inputs=[row(1510)], markers=[[2000, 2600]], viewport=[[300, 0], [2200, 70]],
                     quartz=[[499, 510, 1, 0, 1], [1940, 1941, 2, 0, 1], [2200, 2231, 0, 2, 1]],
                     blocks=[[100, 2, 1, 1, 0, 10], [1900, 1, 3, 1, 0, 70], [1950, 2, 0, 0, 0, 0]],
                     spans={"draw": [[499, 7, 0, 1], [1870, 17, 0, 1], [2310, 20, 0, 1], [2600, 1, 0, 1]]})
        mark, = trackpad.summarize(trace)["marks"]
        self.assertEqual(mark["interval"], [500, 2300])
        self.assertEqual([h[0] for h in mark["hot"]], [20, 17])
        self.assertEqual(mark["inputs"], 1)
        self.assertEqual(mark["quartz"], 2)
        self.assertEqual(mark["callbackAge"][-1], 31)
        self.assertEqual(mark["blocks"], trace["blocks"][1:])
        self.assertEqual(mark["viewport"], [300, 0])
        self.assertEqual(mark["visible"], [trace["blocks"][1]])

    def test_return_before_marker_preserves_original_traversal(self):
        times = [(100, -40), (1900, -90), (1950, -60), (1970, 2), (3100, 60), (3150, 30), (4100, -60)]
        trace = dict(inputs=[], markers=[[4000, 4250]], spans={},
                     quartz=[[t, t + 1, 2, 0, 1, 0, dy] for t, dy in times],
                     viewport=[[1900, 60, 900], [1958, 210, 1222], [3100, 210, 1222], [3160, 120, 1222]],
                     blocks=[[1790, 1, 1, 1, 0, 10], [1940, 2, 3, 1, 80, 60], [3000, 1, 0, 0, 0, 0]])
        mark, = trackpad.summarize(trace)["marks"]
        down, back = mark["approach"]
        self.assertEqual(down["y"], [60, 210])
        self.assertEqual(down["entered"], [[1940, 2, 3]])
        self.assertEqual(down["heights"], [[1958, 322]])
        self.assertEqual(back["visible"], [[2, 3]])
        self.assertEqual(back["y"], [210, 120])
        self.assertEqual(back["heights"], [])

    def test_preparation_and_cancel_do_not_launch(self):
        d = Mock()
        with patch.object(trackpad, "configure"), patch.object(trackpad, "command", return_value="cancel"):
            self.assertIsNone(trackpad.run(d, "architecture", Path("copy.md")))
        d.launch.assert_not_called()
        d.send.assert_not_called()

    def test_cancel_active_trial_does_not_save(self):
        d = Mock()
        with patch.object(trackpad, "configure"), patch.object(trackpad, "begin"), \
                patch.object(trackpad, "command", side_effect=["start", "cancel"]):
            self.assertIsNone(trackpad.run(d, "compat", Path("copy.md")))
        d.send.assert_not_called()

    def test_unsafe_or_truncated_data_rejected(self):
        with tempfile.TemporaryDirectory() as tmp:
            d = Mock(tmp=Path(tmp))
            trace = dict(overflow=False, paint=10, viewport=[[10, 0]], light=True, network={"unsafe": 0},
                         layout=dict(size=17, width=750, font="system", spacing="standard"))
            d.send.return_value = {"trace": trace}
            with self.assertRaises(RuntimeError):
                trackpad.end(d)
            d.send.return_value["historyOff"] = True
            self.assertEqual(trackpad.end(d), trace)
            for change in [dict(overflow=True), dict(network={"unsafe": 1}), dict(viewport=[]), dict(paint=-1)]:
                with patch.dict(trace, change), self.assertRaises(RuntimeError):
                    trackpad.end(d)
            (d.tmp / "key-requests").touch()
            with self.assertRaises(RuntimeError):
                trackpad.end(d)

    def test_package_rejects_linked_assets(self):
        with tempfile.TemporaryDirectory() as tmp:
            data = Path(tmp)
            source = data / "source"
            source.mkdir()
            (source / "assets").symlink_to(data, target_is_directory=True)
            with self.assertRaises(ValueError):
                trackpad.stage(SimpleNamespace(data=data), "compat", source)
            self.assertFalse((data / "package").exists())


if __name__ == "__main__":
    unittest.main()
