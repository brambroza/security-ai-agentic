# Security AI Agentic

ระบบเฝ้าระวังและรับมือ ransomware / AI bot สำหรับโรงงาน SME ที่ **ขออนุญาตก่อนแก้ และย้อนกลับได้ทุกครั้ง**
รับ alert จาก Wazuh และ Zabbix แบ่ง action เป็น 3 ระดับ แจ้งผลกระทบเป็นภาษาไทยผ่าน LINE ให้กดอนุมัติ
แล้วสั่ง FortiGate หรือ Wazuh active response พร้อม rollback อัตโนมัติถ้าระบบหลักล่ม

> Framework โดย GO Along Co., Ltd · ใช้เป็นฐานของบริการ Security MA รายเดือน

```mermaid
flowchart LR
  W[Wazuh] -- alert --> A
  Z[Zabbix] -- webhook --> A
  A[Action Service<br/>.NET 8] -- ผลกระทบ --> N[(NetBox)]
  A -- push + ปุ่ม --> L[LINE OA]
  L -- postback / LIFF + PIN --> A
  A -- block IP / แก้ policy --> F[FortiGate]
  A -- isolate / restart --> W
  A -- ตรวจผล --> Z
  A --- D[(PostgreSQL<br/>audit log)]
  C[Action Console<br/>React + MUI] --> A
```

## หลักการ

| ระดับ | ทำอย่างไร | ตัวอย่าง |
| --- | --- | --- |
| `auto` | ทำทันที แล้วแจ้งใน LINE พร้อมปุ่ม Rollback | drop IP ภายนอกที่ brute force, isolate PC ที่แตะไฟล์ล่อ |
| `approve` | ส่ง LINE พร้อมข้อความผลกระทบ รอคนกดอนุมัติ (บาง action ต้องใช้ PIN) | isolate server, block IP ภายใน, แก้ FortiGate policy |
| `never` | ไม่ทำเอง สร้าง ticket ให้คนจัดการ | ลบไฟล์, แก้ routing |

ตัวกันที่สำคัญ
- AI (LLM) **ไม่มีสิทธิ์เลือก action** ทำได้แค่เรียบเรียงข้อความผลกระทบจากข้อมูลจริงใน NetBox/Zabbix ถ้า LLM ล่มจะใช้ template แทน
- action ที่ไม่อยู่ใน allowlist ของโค้ดจะไม่ถูกทำเลย และ `action-policy.json` ที่มี action แปลกปลอมจะโหลดไม่ขึ้น
- เครื่องที่ไม่อยู่ใน NetBox ห้ามทำอัตโนมัติ, auto ถี่ผิดปกติจะถูกเปลี่ยนเป็นขออนุญาต
- ไม่มีใครตอบภายในเวลาที่กำหนด → หมดอายุและ escalate **ไม่ทำเอง**
- ตรวจลายเซ็น LINE ทุก request, postback ส่งแค่ id, อนุมัติแบบ atomic กันกดซ้ำ, PIN ผิด 5 ครั้งล็อก 15 นาที
- เก็บ snapshot ก่อนแก้ policy และตรวจผลด้วย Zabbix ถ้าไม่ผ่านจะ rollback ทันที
- `audit_log` เพิ่มได้อย่างเดียว (trigger กันแก้และลบ)

## โครงสร้าง repo

```
src/ActionService/          .NET 8 minimal API
  action-policy.json        กฎว่า alert แบบไหนทำอะไร ระดับไหน
  Policy/  Alerts/          จัดระดับ, แปลง alert
  Services/                 pipeline, อนุมัติ, runner (snapshot → ทำ → ตรวจผล → rollback), workers
  Integrations/             LINE, FortiGate, Wazuh, NetBox, Zabbix, Ollama
  Endpoints/                /alerts, /line/webhook, /liff/api, /api (console)
  wwwroot/liff/             หน้า LIFF สำหรับใส่ PIN และดูรายละเอียดใน LINE
web/console/                Action Console (React + MUI) เสิร์ฟที่ /console
tests/ActionService.Tests/  xUnit
tests/detection/            จำลองพฤติกรรม ransomware / spyware แล้วตรวจว่า rule ยิงครบ
deploy/                     docker-compose, schema, config ของ Wazuh / Zabbix / FortiGate / NetBox
docs/                       ขั้นตอนติดตั้งและสถาปัตยกรรม
```

## เริ่มใช้งาน

```bash
cd deploy
cp .env.example .env          # ใส่ค่าจริง แล้ว chmod 600 .env
docker compose up -d --build
docker compose run --rm actionsvc hash-pin 482913   # ได้ hash ไปใส่ตาราง approver
```

ขั้นตอนเต็ม (LINE OA, LIFF, Wazuh, Zabbix, FortiGate, NetBox, Cloudflare Tunnel): [docs/setup.md](docs/setup.md)
ออกแบบ network (core switch L2, FortiGate เป็น gateway): [docs/network-design.md](docs/network-design.md)

## Endpoint

| Method | Path | ใช้กับ | Auth |
| --- | --- | --- | --- |
| POST | `/alerts/{wazuh\|zabbix}` | Wazuh integration, Zabbix webhook | `X-Api-Key` |
| POST | `/line/webhook` | LINE Messaging API | `x-line-signature` |
| GET/POST | `/liff/api/requests/{id}[/{act}]` | หน้า LIFF | LINE ID token + PIN |
| GET/POST | `/api/...` | Action Console (LAN เท่านั้น) | `X-Console-Key` + PIN ของผู้อนุมัติ |
| GET | `/health` | monitoring | - |

## พัฒนา

```bash
dotnet test                                  # unit tests
cd web/console && npm install && npm run dev # console ที่ http://localhost:5173/console/ (proxy /api → :8080)
```

## สถานะ

- ผ่าน: unit test 40 รายการ (policy, parser, LINE signature/postback, PIN, template), schema บน PostgreSQL 16, type-check และ build ของ console, regex ของ rule ทุกตัวกับตัวอย่าง 27 กรณี, test ของ checker 4 รายการ
- **ยังไม่ได้ทดสอบกับอุปกรณ์จริง**: rule 100103 และ 100110–100116 บน Wazuh จริง (ใช้ `tests/detection`), Wazuh API active response (รูปแบบ body และชื่อ command ต่างกันได้ตามเวอร์ชัน), FortiOS REST API, สคริปต์ PowerShell บน Windows, LIFF บนมือถือจริง
- ต้องทดสอบใน lab ตาม checklist ใน [docs/setup.md](docs/setup.md#12-ทดสอบก่อนส่งมอบ) ก่อนใช้กับลูกค้า
