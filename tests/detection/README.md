# ทดสอบการตรวจจับ (detection tests)

ทดสอบว่า rule ใน `deploy/wazuh/manager/local_rules.xml` ยิงจริงเมื่อเกิดพฤติกรรมของ ransomware / spyware
ทุกขั้นเป็นการจำลองแบบปลอดภัย ไม่มีมัลแวร์จริง แต่ให้รันบน VM ใน lab ที่ทำ snapshot ไว้เท่านั้น

| ขั้น | เทคนิค | Rule | จำลองอย่างไร |
| --- | --- | --- | --- |
| R1 | T1486 | 100100 | rename ไฟล์ล่อแล้วเปลี่ยนกลับ |
| R2 | T1486 | 100101 | แก้ไฟล์ทดสอบ 60 ไฟล์ใน share |
| R3 | T1490 | 100102 | vssadmin delete shadows กับ id ที่ไม่มีอยู่ |
| R4 | T1489 | 100103 | sc.exe stop VSS |
| S1 | T1555.003 | 100110 | สร้างไฟล์ชื่อ Login Data ปลอม |
| S2 | T1056.001 | 100111 | เรียก GetAsyncKeyState 1 ครั้ง |
| S3 | T1113 | 100112 | CopyFromScreen 1x1 pixel |
| S4 | T1547.001 | 100113 | เขียน HKCU Run แล้วลบ |
| S5 | T1567.002 | 100115 | รัน whoami.exe ในชื่อ rclone.exe |
| F1 | T1071.001 | 100114 | replay log FortiGate (Newly Registered Domain) |
| F2 | T1041 | 100116 | replay log FortiGate (ส่งออก 300 MB) |

## ก่อนเริ่ม

- เครื่องเหยื่อติด Wazuh agent ด้วย `deploy/wazuh/agent-windows/install-agent.ps1` แล้ว (มีไฟล์ล่อ + Script Block Logging)
- Sysmon config รวม `deploy/wazuh/agent-windows/sysmon-additions.xml` แล้ว
- manager ใส่ `local_rules.xml` และ `agent.conf` ล่าสุด แล้ว restart

## ขั้นตอน

1. บนเครื่องเหยื่อ (Run as Administrator)

   ```powershell
   .\Invoke-DetectionSim.ps1 -Scenario all -WatchPath D:\Share -IUnderstandThisIsALab
   ```

   จดเวลาที่พิมพ์ออกมาท้ายสุด

2. รอ 1–2 นาที แล้วบน Wazuh manager

   ```bash
   python3 check-detections.py --since <เวลาจากข้อ 1> --agent <ชื่อเครื่อง> --scenario all
   sudo ./replay-fortigate.sh
   ```

3. ทุก MISS ให้เปิด ticket: ดูว่า log เข้ามาไหม (archives.json) → decoder ถูกไหม (wazuh-logtest) → rule ถูกไหม
4. ดูใน LINE / Action Console ว่าระบบสร้างคำขอตาม `action-policy.json` (isolate รออนุมัติ, drop C2 อัตโนมัติ)
5. ย้อน snapshot ของเครื่องเหยื่อ

ใช้ `--json` เพื่อแนบผลในรายงานสรุปหลังซ้อม

## ทดสอบตัว checker เอง

```bash
python3 -m unittest -v tests/detection/test_check_detections.py
```

ต้องใช้ Python 3.10 ขึ้นไป
