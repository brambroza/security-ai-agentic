# ติดตั้ง Security AI Agentic

ตัวอย่างใช้ IP ตาม topology นี้ แก้ให้ตรงกับหน้างาน

| เครื่อง | IP | VLAN |
| --- | --- | --- |
| FortiGate | 10.0.0.1 | ทุก VLAN วิ่งผ่าน |
| Wazuh server | 10.0.0.10 | 99 Management |
| Action Service + PostgreSQL | 10.0.0.20 | 99 Management |
| Zabbix server | 10.0.0.21 | 99 Management |
| NetBox | 10.0.0.30 | 99 Management |

แพ็กบริการ 6 ส่วน ตั้งค่าที่หัวข้อไหน

| ส่วนของแพ็ก | หัวข้อ |
| --- | --- |
| 1. Endpoint (Wazuh agent, FIM, ไฟล์ล่อ, isolate) | 4 |
| 2. Network (FortiGate log + block IP) | 6 และ [network-design.md](network-design.md) |
| 3. Backup แบบ immutable | 9 |
| 4. AI layer (Action Service + LINE อนุมัติ) | 1, 2, 3, 7, 8 |
| 5. Web bot protection (add-on) | 10 |
| 6. Dashboard ลูกค้า + รายงานรายเดือน | 5, 11 |

ลำดับที่แนะนำ: 4 → 5 → 6 → 9 → 7 → 1 → 2 → 3 → 8 → 12 (ทดสอบ) → 10 และ 11 ทีหลัง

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

ติดตั้ง Wazuh server (all-in-one) บน VM Ubuntu 22.04/24.04 ใน VLAN Management สเปกเริ่มต้น 4 vCPU, 8 GB RAM, disk 50 GB ขึ้นไป (ประมาณ 25 agent เก็บ log 90 วัน)
เช็กเวอร์ชันล่าสุดที่ documentation.wazuh.com ก่อน แล้วแทน `4.x` ด้วยเลขจริง

```bash
curl -sO https://packages.wazuh.com/4.x/wazuh-install.sh
sudo bash ./wazuh-install.sh -a        # จด password ของ admin ที่แสดงตอนจบ
```

เปิดพอร์ตจาก VLAN อื่นเข้า Wazuh: 1514/tcp (event), 1515/tcp (ลงทะเบียน agent), 514/udp (syslog FortiGate), 55000/tcp (API เฉพาะจาก Action Service), 443/tcp (dashboard เฉพาะ IP ผู้ดูแล)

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

Zabbix agent 2 บนเครื่อง Windows (Run as Administrator):

```powershell
msiexec /i zabbix_agent2-<เวอร์ชัน>-windows-amd64-openssl.msi /qn SERVER=10.0.0.21 SERVERACTIVE=10.0.0.21 HOSTNAME=%COMPUTERNAME%
```

ผูก template "Windows by Zabbix agent active" แล้วเพิ่ม item + trigger เฝ้าตัวป้องกัน (ถ้า agent ถูกปิด อาจแปลว่าผู้บุกรุกกำลังปิดตัวป้องกัน):

| Item key | Trigger | Severity |
| --- | --- | --- |
| `service.info[WazuhSvc]` | `last(/Windows security/service.info[WazuhSvc])<>0` | High |
| `service.info[Sysmon64]` | `last(/Windows security/service.info[Sysmon64])<>0` | High |

(`service.info` คืนค่า 0 เมื่อ service กำลังทำงาน, "Windows security" คือชื่อ template ที่สร้างเอง)

Switch, FortiGate, NAS: ใช้ template SNMP ของแต่ละยี่ห้อ เฝ้าพอร์ต uplink, CPU, session และ disk health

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

## 9. Backup แบบ immutable (Synology)

backup คือสิ่งที่ทำให้ลูกค้าไม่ต้องจ่ายค่าไถ่ ถ้าการตรวจจับพลาด

1. NAS อยู่ VLAN 50, **ไม่ join AD**, ปิดบัญชี admin เดิม สร้างบัญชีผู้ดูแลใหม่พร้อม 2FA
2. Shared folder ที่เก็บ backup ต้องอยู่บน volume แบบ Btrfs
3. Snapshot Replication → Snapshots → เลือก shared folder → Settings → ตั้ง schedule ทุก 1 ชั่วโมง
4. ติ๊ก Immutable snapshots และตั้ง protection period: Synology แนะนำ 7–14 วัน ติ๊กแล้วยกเลิกเองไม่ได้จนกว่าจะครบกำหนด
5. Retention: เก็บ snapshot รายชั่วโมง 48 ชั่วโมง, รายวัน 30 วัน (ต้องมี protection period ยาวกว่าเวลาที่ผู้โจมตีอาจแฝงตัว)
6. Off-site: Hyper Backup ไป NAS อีกสาขาหรือ cloud วันละครั้ง ใช้บัญชีปลายทางที่ลบ version เก่าไม่ได้
7. ส่ง log ของ NAS (syslog) เข้า Wazuh และให้ Zabbix เฝ้าว่า backup job สำเร็จทุกวัน
8. ทดสอบ restore ทุกเดือน: กู้ 1 โฟลเดอร์ไปที่ปลอดภัย, จับเวลา, จดในรายงานรายเดือน

Server ไม่ใช่ Synology: ใช้ Veeam + hardened Linux repository หรือ restic + rest-server แบบ `--append-only` ตามหลักเดียวกัน

## 10. Web bot protection (add-on)

ใช้กับเว็บหรือระบบที่ลูกค้าเปิดสู่ internet วางไว้บนเครื่อง reverse proxy (nginx)

**CrowdSec: กัน brute force, scanner และ IP ที่ community รายงาน**

```bash
curl -s https://install.crowdsec.net | sudo sh
sudo apt install crowdsec
sudo cscli collections install crowdsecurity/nginx crowdsecurity/base-http-scenarios
sudo apt install crowdsec-nginx-bouncer          # หรือ crowdsec-firewall-bouncer-nftables
sudo systemctl reload crowdsec
sudo cscli bouncers list && sudo cscli metrics
```

- ตอนติดตั้ง CrowdSec จะหา nginx เองและสร้าง `/etc/crowdsec/acquis.d/setup.nginx.yaml` ถ้า log อยู่ที่อื่นให้แก้ path ในไฟล์นั้น
- whitelist IP ของบริษัท สาขา และ GO Along ที่ `/etc/crowdsec/parsers/s02-enrich/my-allowlist.yaml` ก่อนเปิดใช้จริง
- ดูว่าบล็อกใครอยู่: `sudo cscli decisions list` ปลดบล็อก: `sudo cscli decisions delete --ip <IP>`
- ติด Wazuh agent บนเครื่องนี้ด้วย เพื่อให้ log ของ nginx เข้า Wazuh

**Anubis: กัน AI scraper ที่ยิงหนักจนเว็บช้า** (เปิดเฉพาะเว็บที่มีปัญหานี้)

```yaml
# docker-compose.yml บนเครื่อง reverse proxy
services:
  anubis:
    image: ghcr.io/techarohq/anubis:latest     # production ให้ pin เวอร์ชัน
    environment:
      BIND: ":8923"
      TARGET: "http://app:3000"                 # เว็บของลูกค้า
      DIFFICULTY: "4"
      METRICS_BIND: ":9090"
    restart: unless-stopped
```

```nginx
location / {
    proxy_pass http://127.0.0.1:8923;
    proxy_set_header Host $host;
    proxy_set_header X-Real-IP $remote_addr;
}
```

- ถ้าไม่ตั้ง `POLICY_FNAME` Anubis จะใช้ bot policy ตั้งต้นที่มากับ image เริ่มจากค่านี้ก่อน
- ทดสอบว่า Google ยัง index ได้ (Search Console) และระบบที่เรียก API ของเว็บโดยตรงยังใช้ได้ ถ้าไม่ได้ให้เพิ่ม allow rule ใน policy
- ใส่ robots.txt ที่บล็อก AI crawler ด้วย (รายชื่อจาก repo ai-robots-txt/ai.robots.txt)

## 11. Dashboard ลูกค้าและรายงานรายเดือน

**Dashboard:** ใช้ Zabbix dashboard ที่มีอยู่แล้ว เพิ่ม widget ที่ดึง `GET /api/summary` ของ Action Service ผ่าน backend ของ dashboard เท่านั้น
ห้ามส่ง Console key ไปที่ browser ของลูกค้า

**รายงานรายเดือน** (ทำวันที่ 1 ของเดือน):

```sql
-- สรุป action ของเดือนก่อน
select action, tier, status, count(*)
from action_request
where created_at >= date_trunc('month', now() - interval '1 month')
  and created_at <  date_trunc('month', now())
group by 1, 2, 3 order by 1, 2, 3;

-- เวลาอนุมัติเฉลี่ย (นาที, median)
select percentile_cont(0.5) within group (order by extract(epoch from approved_at - created_at)) / 60
from action_request
where tier = 'approve' and approved_at is not null
  and created_at >= date_trunc('month', now() - interval '1 month')
  and created_at <  date_trunc('month', now());
```

เนื้อหารายงาน (ภาษาทางการ):
1. สรุป 3 บรรทัด: เหตุการณ์สำคัญ, ระบบหยุดอะไรได้, สิ่งที่ลูกค้าต้องทำ
2. ตัวเลขจาก SQL ด้านบน + uptime จาก Zabbix
3. ผลทดสอบ restore และผลซ้อม (ถ้ามี)
4. rule หรือ policy ที่ปรับในเดือนนั้น และเหตุผล
5. งานค้าง เช่น เครื่องที่ยังไม่ได้ติด agent หรือ patch ที่ต้องลง

Wazuh dashboard สร้าง PDF ของ security events ได้จากหน้า Reporting ใช้แนบท้ายรายงาน

## 12. ทดสอบก่อนส่งมอบ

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
