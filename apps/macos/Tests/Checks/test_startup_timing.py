"""Synthetic clocks only. No apps, system preferences or archived runs required."""
from contextlib import redirect_stdout
import io
import json
from pathlib import Path
import sys
import unittest
from unittest.mock import Mock, patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Scripts"))
import startup_timing as timing
import bench


def sample(trial=1, *, hot=True, prep=10000000, delivery=20000000):
    sent = (100 + trial + 50 * hot) * 10**9
    request = sent + prep
    received = request + delivery
    observed = received + 70_000_000
    pid = 99 if hot else trial
    r = dict(trial=trial, test="hot-md" if hot else "cold-md", event="ready",
             file="second.markdown" if hot else "sample.md", windows=1 + hot, version=1,
             topBlock=0, scrollable=True, contrast=22, peakFootprint=2**20, peakBytes=2**21,
             windowFrame=[860, 710], language="zh-Hans", active=False, memory=False,
             pid=pid, requestPID=pid, sent=sent, request=request, received=received,
             start=received + 1, prepared=received + 2, applied=received + 3,
             observed=observed, time=observed + 1)
    r.update(timing.measure(r))
    return r


def legacy(row):
    return {k: v for k, v in row.items() if k not in timing.REQUEST_FIELDS}


class TimingTests(unittest.TestCase):
    def setUp(self):
        self.output = io.StringIO()
        capture = redirect_stdout(self.output)
        capture.__enter__()
        self.addCleanup(capture.__exit__, None, None, None)

    def test_nanoseconds_and_legacy_rounding(self):
        row = sample(prep=10_000_001)
        self.assertEqual(timing.measure(row), dict(ms=100, sentRequestMs=10.000001, requestReceivedMs=20,
                                                   receivedObservedMs=70, requestObservedMs=90))
        for key in ("sent", "request", "requestPID", "received", "start", "prepared", "applied",
                    "observed", "time", "pid"):
            incomplete = row.copy()
            incomplete.pop(key)
            with self.subTest(key=key), self.assertRaises(ValueError):
                timing.measure(incomplete)
        for changes in (dict(requestPID=10), dict(request=row["received"] + 1),
                        dict(request=row["request"] / 1000), dict(start=True),
                        dict(applied=row["prepared"] - 1), dict(sent=row["observed"] - 30 * 10**9)):
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                timing.measure(dict(row, **changes))

    def test_two_ranks_and_exact_threshold(self):
        rows = [sample(i) for i in range(1, 28)]
        rows += [sample(28, delivery=80_000_001), sample(29, delivery=80_000_000),
                 sample(30, prep=120_000_000)]
        timing.report("hot-md", rows)
        result = self.output.getvalue()
        self.assertIn("sent→observed ms  median 100.000  P95 160.000  max 210.000  first 100.000"
                      "  >150 ms 3/30  #28 sent→request 10.000", result)
        self.assertIn("request→observed ms  median 90.000  P95 150.000  max 150.000  first 90.000"
                      "  >150 ms 1/30  #29", result)

    def test_reject_mixed_or_invalid_rows(self):
        first, second = sample(), sample(2)
        for bad in (first, legacy(second), dict(second, pid=1, requestPID=1),
                    dict(second, file="sample.md"), dict(second, contrast=21), dict(second, topBlock=1),
                    dict(second, scrollable=False), dict(second, ms=101), dict(second, sentRequestMs=10_000),
                    dict(second, memory=True), dict(second, windowFrame=[760, 620]),
                    {k: v for k, v in second.items() if k != "requestObservedMs"}):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                timing.report("hot-md", [first, bad])
        with self.assertRaises(ValueError):
            timing.report("cold-md", [sample(hot=False), dict(sample(2, hot=False), pid=1, requestPID=1)])

    def test_replay_versions(self):
        cold, hot = sample(hot=False), sample()

        def run(a, b, **env):
            path = Mock()
            records = [dict(test="environment", **env), a, b, dict(test="end", failedChecks=0)]
            path.read_text.return_value = "\n".join(map(json.dumps, records))
            timing.replay(path)

        run(legacy(cold), legacy(hot))
        self.assertIn("legacy, no request clock", self.output.getvalue())
        self.assertNotIn("request→", self.output.getvalue())
        run(cold, hot, startupClock=2)
        self.assertIn("request→observed ms  median 90.000  P95 -", self.output.getvalue())
        with self.assertRaises(ValueError):
            run(cold, legacy(hot), startupClock=2)
        with self.assertRaises(ValueError):
            run(legacy(cold), legacy(hot), startupClock=2)
        with self.assertRaises(ValueError):
            run(cold, hot)

    def test_warm_launch_verifies_process_before_delivery(self):
        driver = Mock(pid=None)
        with patch.object(bench.sp, "check_output") as send:
            with self.assertRaises(RuntimeError):
                bench.Driver.launch(driver, "sample.md")
            driver.pid = 42
            driver.verify_process.side_effect = RuntimeError("identity mismatch")
            with self.assertRaises(RuntimeError):
                bench.Driver.launch(driver, "sample.md")
            driver.verify_process.assert_called_once_with(42)
            send.assert_not_called()

    def test_sender_reply_belongs_to_this_launch(self):
        row = sample()
        doc = row["file"]
        sender = f"{row['pid']} {row['request']}".encode()
        driver = Mock(pid=row["pid"], tmp=Path.cwd(), data=Path.cwd(), trace=False)
        for reply, message in [(sender, row), (b"99", row), (b"99 bad", row), (b"98 10", row),
                               (sender, dict(row, file="other.md")), (sender, dict(row, pid=3))]:
            with self.subTest(reply=reply), patch.object(bench.sp, "check_output", return_value=reply), \
                    patch.object(bench, "now", side_effect=[row["sent"], row["time"]]):
                driver.wait.return_value = {k: v for k, v in legacy(message).items() if k not in ("ms", "sent")}
                if reply == sender and message == row:
                    self.assertEqual(bench.Driver.launch(driver, doc), row)
                else:
                    with self.assertRaises((ValueError, RuntimeError)):
                        bench.Driver.launch(driver, doc)


if __name__ == "__main__":
    unittest.main()
