# ติดตั้ง Security AI Agentic

ตัวอย่างใช้ IP ตาม topology นี้ แก้ให้ตรงกับหน้างาน

| เครื่อง | IP | VLAN |
| --- | --- | --- |
| FortiGate | 10.0.0.1 | ทุก VLAN วิ่งผ่าน |
| Wazuh server | 10.0.0.10 | 99 Management |
| Action Service + PostgreSQL | 10.0.0.20 | 99 Management |
| Zabbix server | 10.0.0.21 | 99 Management |
| NetBox | 10.0.0.30 | 99 Management |

## 1. LINE OA และ LIFF

1. LINE Developers → สร้าง **Messaging API channel** สำหรับ SecOps
   - จด Channel secret และออก Channel access token (long-lived)
   - Webhook URL: `https://secops.example.co.th/line/webhook` เปิด Use webhook
   - เชิญบอทเข้ากลุ่ม LINE ของทีม แล้วเอา `groupId` จาก log ของ webhook มาใส่ `LINE_TO`
2. สร้าง **LINE Login channel** (provider เดียวกัน) → เพิ่ม LIFF app
   - Endpoint URL: `https://secops.example.co.th/liff/`
   - Scope: `openid`, `profile` · Size: Tall
   - จด LIFF ID และ Channel ID ของ LINE Login ใส่ `LINE_LIFF_ID`, `LINE_LOGIN_CHANNEL_ID`
3. LINE userId ของผู้อนุมัติแต่ละคน: ให้กดปุ่มใดก็ได้ในกลุ่ม แล้วดูจาก audit log (event `denied`) ใน Console

## 2. Action Service

```bash
cd deploy
cp .env.example .env && chmod 600 .env    # ใส่ค่าทั้งหมด
cp /path/to/internal-ca.crt certs/        # CA ของ FortiGate/Wazuh ถ้าใช้ cert ภายใน
docker compose up -d --build
docker compose logs -f actionsvc
```

ตั้งผู้อนุมัติ:

```bash
docker compose run --rm actionsvc hash-pin 482913
docker compose exec db psql -U actionsvc -c \
  "update approver set pin_hash='pbkdf2\$210000\$...' where line_user_id='U...';"
```

แก้รายชื่อใน `db/seed-approvers.sql` ก่อน `up` ครั้งแรก หรือ insert เองภายหลัง

## 3. ทางเข้าจาก internet (Cloudflare Tunnel)

LINE ต้องเรียก webhook และเปิดหน้า LIFF ผ่าน HTTPS สาธารณะ ใช้ Tunnel แทนการเปิด port forward เข้า Management VLAN

1. Cloudflare Zero Trust → Tunnels → สร้าง tunnel แล้วใส่ token ที่ `CF_TUNNEL_TOKEN`
2. Public hostname `secops.example.co.th` → `http://actionsvc:8080`
3. ตั้ง WAF rule ให้ผ่านเฉพาะ path `/line/webhook` และ `/liff/*` **ห้ามเปิด `/api` และ `/console`**
4. `docker compose --profile tunnel up -d`

## 4. Wazuh

Manager (`deploy/wazuh/manager/`)
1. `custom-actionsvc` → `/var/ossec/integrations/` แล้ว `chown root:wazuh` และ `chmod 750`
2. เพิ่ม `ossec-snippet.xml` ใน `/var/ossec/etc/ossec.conf` (แก้ `INGEST_API_KEY` และ IP)
3. `local_rules.xml` → `/var/ossec/etc/rules/` ทดสอบด้วย `/var/ossec/bin/wazuh-logtest` และ `tests/detection/replay-fortigate.sh`
   - rule 100110–100113 ต้องใช้ Sysmon config ที่รวม `sysmon-additions.xml` และ PowerShell Script Block Logging
4. `agent_groups -a -g cust-abc` แล้ววาง `agent.conf` ที่ `/var/ossec/etc/shared/cust-abc/`
5. สร้าง API user `actionsvc` ที่มีสิทธิ์ `active-response:command` และ `agent:read` เท่านั้น
6. `systemctl restart wazuh-manager`

Agent บน Windows (`deploy/wazuh/agent-windows/`)
1. แปลงสคริปต์เป็น exe: `Install-Module ps2exe` แล้ว `Invoke-ps2exe .\isolate.ps1 .\isolate.exe` (ทำแบบเดียวกันกับ `unisolate` และ `restart-service`)
2. `.\install-agent.ps1 -Manager 10.0.0.10 -Group cust-abc -Version <เวอร์ชัน>`
3. ใส่ IP ที่ต้องเข้าเครื่องได้แม้ถูก isolate (เช่นเครื่องผู้ดูแล) ใน `active-response\bin\isolate-allow.txt`

> รูปแบบ body ของ `PUT /active-response` และวิธีส่ง argument ให้ Windows AR ต่างกันได้ตามเวอร์ชัน
> ตรวจกับ documentation.wazuh.com ของเวอร์ชันที่ใช้ แล้วทดสอบบน VM ก่อน

## 5. Zabbix (6.4 ขึ้นไป)

1. Alerts → Media types → Create → Type: Webhook → วางสคริปต์จาก `deploy/zabbix/webhook.js` และใส่ parameter ตามหัวไฟล์
2. สร้าง user `actionsvc` ผูก media type นี้ และออก API token (สิทธิ์อ่าน host/problem) ใส่ `ZABBIX_TOKEN`
3. Trigger action: ส่งทั้ง problem และ recovery ไปที่ user นี้
4. ตั้งชื่อ host ใน Zabbix ให้ตรงกับชื่อ agent ใน Wazuh และ device ใน NetBox

## 6. FortiGate

รันคำสั่งใน `deploy/fortigate/actionsvc.conf` แล้วเอา API key ใส่ `FGT_TOKEN`
อย่าลืมย้าย policy `WAZUH_BLOCK_IN` ขึ้นบนสุด และสร้าง admin break-glass ไว้ 1 บัญชี

## 7. NetBox

สร้าง custom fields ตาม `deploy/netbox/custom-fields.md` และกรอกให้ครบทุกเครื่องสำคัญ
ข้อความผลกระทบใน LINE ดีได้เท่ากับข้อมูลในนี้

## 8. Policy

แก้ `src/ActionService/action-policy.json` (mount เข้า container ที่ `/config/action-policy.json`) แล้ว `docker compose restart actionsvc`
ถ้าไฟล์ผิดหรือมี action ที่ไม่รู้จัก service จะไม่ start

เริ่มต้นแนะนำให้เปลี่ยน `tier` ทุกกฎเป็น `approve` 1–2 สัปดาห์ ดูว่ามี false positive แค่ไหน แล้วค่อยเปิด `auto`

## 9. ทดสอบก่อนส่งมอบ

ทดสอบการตรวจจับ ransomware / spyware ทั้งชุดด้วย [tests/detection](../tests/detection/README.md) ก่อน แล้วค่อยไล่ตารางด้านล่าง

ทดสอบบน VM ที่ทำ snapshot ไว้เท่านั้น

| ทดสอบ | วิธี | ผลที่ต้องได้ |
| --- | --- | --- |
| Canary | rename ไฟล์ใน `D:\Share\000_canary` | rule 100100 → isolate อัตโนมัติ → LINE แจ้งพร้อมปุ่ม Rollback |
| Shadow copy | Atomic Red Team T1490 | rule 100102 → isolate |
| Mass change | สคริปต์แก้ไฟล์ 100 ไฟล์ใน share | rule 100101 → LINE ขออนุญาตพร้อมผลกระทบ |
| อนุมัติ | กดอนุมัติใน LINE | isolate สำเร็จ, Zabbix ตรวจ ERP ผ่าน, audit ครบ |
| PIN | กดอนุมัติด้วย PIN ผิด 5 ครั้ง | ถูกล็อก 15 นาที |
| หมดเวลา | ไม่กดอะไร 15 นาที | สถานะ expired + แจ้ง escalate, ไม่มี action เกิดขึ้น |
| Rollback | กด Rollback | ปลด isolate / ปลดบล็อกได้จริง |
| Brute force | login VPN ผิดหลายครั้งจาก IP ทดสอบ | IP เข้า `WAZUH_BLOCK`, ปลดเองเมื่อครบ TTL |
| แก้ policy | เสนอจาก Console แล้วทำให้ ERP ล่มโดยตั้งใจ | rollback จาก snapshot อัตโนมัติ |
| LLM ล่ม | หยุด Ollama | ยังส่งข้อความผลกระทบแบบ template ได้ |

ก่อนเปิดใช้กับลูกค้า
- [ ] เปิดแบบ approve อย่างเดียว 1–2 สัปดาห์ ปรับ rule และ whitelist
- [ ] API user ของ FortiGate/Wazuh มีสิทธิ์น้อยสุดและจำกัด IP ต้นทาง
- [ ] มี break-glass admin บน FortiGate ที่ Action Service แตะไม่ได้
- [ ] สัญญาระบุชัดว่าเป็นบริการ "ตรวจจับและลดความเสียหาย" และเวลาตอบสนอง
