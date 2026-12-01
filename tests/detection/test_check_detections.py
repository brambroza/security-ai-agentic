import importlib.util
import io
import unittest
from contextlib import redirect_stdout
from pathlib import Path

HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location("cd", HERE / "check-detections.py")
cd = importlib.util.module_from_spec(spec)
spec.loader.exec_module(cd)
FIX = str(HERE / "fixtures" / "alerts.json")


class CheckDetectionsTest(unittest.TestCase):
    def run_main(self, *args):
        buf = io.StringIO()
        with redirect_stdout(buf):
            code = cd.main(["--alerts", FIX, *args])
        return code, buf.getvalue()

    def test_timestamp_formats(self):
        a = cd.parse_ts("2026-12-01T10:15:00.000+0700")
        b = cd.parse_ts("2026-12-01T03:15:00Z")
        self.assertEqual(a, b)

    def test_ignores_alerts_before_since_and_other_agents(self):
        since = cd.parse_ts("2026-12-01T03:15:00Z")
        found = cd.load_alerts(Path(FIX), since, "PC-LAB-01")
        self.assertEqual(round((found[100100] - since).total_seconds()), 20)
        self.assertNotIn(100103, found)       # เครื่องอื่น
        self.assertIn(100114, found)          # alert ของ FortiGate อยู่ใต้ manager

    def test_fortigate_scenario_passes(self):
        code, out = self.run_main("--since", "2026-12-01T03:15:00Z", "--scenario", "fortigate")
        self.assertEqual(code, 0)
        self.assertIn("จับได้ 2/2", out)

    def test_ransomware_scenario_reports_miss(self):
        code, out = self.run_main("--since", "2026-12-01T03:15:00Z", "--agent", "PC-LAB-01", "--scenario", "ransomware")
        self.assertEqual(code, 1)
        self.assertIn("MISS  R4", out)
        self.assertIn("จับได้ 3/4", out)


if __name__ == "__main__":
    unittest.main()
