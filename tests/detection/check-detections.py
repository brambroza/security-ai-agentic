#!/usr/bin/env python3
"""ตรวจว่า rule ที่คาดไว้ใน plan.json เกิด alert จริงหลังรันการจำลอง

รันบน Wazuh manager:
  python3 check-detections.py --since 2026-12-01T03:15:00Z --agent PC-LAB-01
  python3 check-detections.py --since 2026-12-01T03:15:00Z --scenario spyware

อ่าน /var/ossec/logs/alerts/alerts.json (บรรทัดละ 1 alert) ไม่ต้องใช้ library ภายนอก
exit code 0 = จับได้ครบ, 1 = มีจุดที่จับไม่ได้
"""
import argparse
import json
import sys
from datetime import datetime, timezone
from pathlib import Path

HERE = Path(__file__).resolve().parent


def parse_ts(value: str) -> datetime:
    """รองรับ 2026-12-01T10:15:30.123+0700, +07:00 และ Z"""
    v = value.strip().replace("Z", "+00:00")
    if len(v) > 5 and v[-5] in "+-" and v[-3] != ":":
        v = v[:-2] + ":" + v[-2:]
    dt = datetime.fromisoformat(v)
    return dt if dt.tzinfo else dt.replace(tzinfo=timezone.utc)


def load_alerts(path: Path, since: datetime, agent: str | None):
    """คืน dict rule_id -> เวลาแรกที่พบ หลัง since"""
    first: dict[int, datetime] = {}
    with path.open(encoding="utf-8", errors="replace") as f:
        for line in f:
            line = line.strip()
            if not line:
                continue
            try:
                a = json.loads(line)
                ts = parse_ts(a["timestamp"])
                rid = int(a["rule"]["id"])
            except (ValueError, KeyError, TypeError):
                continue
            if ts < since:
                continue
            if agent and a.get("agent", {}).get("name", "").lower() != agent.lower() and \
                    a.get("agent", {}).get("id") != "000":
                continue  # alert จาก FortiGate อยู่ใต้ manager (agent 000)
            if rid not in first or ts < first[rid]:
                first[rid] = ts
    return first


def evaluate(plan: dict, found: dict, since: datetime, scenario: str):
    rows = []
    for step in plan["steps"]:
        if scenario != "all" and step["scenario"] != scenario:
            continue
        ts = found.get(step["expect_rule"])
        rows.append({
            "id": step["id"],
            "technique": step["technique"],
            "rule": step["expect_rule"],
            "ok": ts is not None,
            "latency_s": None if ts is None else round((ts - since).total_seconds()),
            "what": step["what"],
        })
    return rows


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--since", required=True, help="เวลาที่เริ่มจำลอง (ISO 8601) จาก Invoke-DetectionSim.ps1")
    ap.add_argument("--alerts", default="/var/ossec/logs/alerts/alerts.json")
    ap.add_argument("--plan", default=str(HERE / "plan.json"))
    ap.add_argument("--agent", help="ชื่อ agent ของเครื่องเหยื่อ")
    ap.add_argument("--scenario", default="all", choices=["all", "ransomware", "spyware", "fortigate"])
    ap.add_argument("--json", action="store_true", help="พิมพ์ผลเป็น JSON (ใช้แนบรายงาน)")
    args = ap.parse_args(argv)

    since = parse_ts(args.since)
    plan = json.loads(Path(args.plan).read_text(encoding="utf-8"))
    rows = evaluate(plan, load_alerts(Path(args.alerts), since, args.agent), since, args.scenario)

    if args.json:
        print(json.dumps(rows, ensure_ascii=False, indent=2))
    else:
        for r in rows:
            status = "PASS" if r["ok"] else "MISS"
            lat = f"{r['latency_s']}s" if r["ok"] else "-"
            print(f"{status}  {r['id']:<3} {r['technique']:<10} rule {r['rule']}  {lat:>6}  {r['what']}")
        passed = sum(r["ok"] for r in rows)
        print(f"\nจับได้ {passed}/{len(rows)}")
    return 0 if rows and all(r["ok"] for r in rows) else 1


if __name__ == "__main__":
    sys.exit(main())
