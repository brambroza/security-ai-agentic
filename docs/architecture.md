# สถาปัตยกรรม

## Network

```mermaid
flowchart TB
  I[Internet<br/>LINE API · Off-site backup · ผู้โจมตี] --- F
  F[FortiGate<br/>gateway ของทุก VLAN · policy · log]
  F ===|802.1Q trunk บน LACP 2 เส้น| C[Core switch<br/>L2 เท่านั้น ไม่ route]
  C --- U[VLAN 10 Users<br/>PC + Wazuh agent + Sysmon + Zabbix agent]
  C --- S[VLAN 20 Servers<br/>File server, ERP + Wazuh agent + FIM]
  C --- M[VLAN 99 Management<br/>Wazuh · Zabbix · Action Service · NetBox]
  C --- B[VLAN 50 Backup<br/>NAS immutable snapshot ไม่ join AD]
  CF[Cloudflare Tunnel] -. /line/webhook, /liff/* .- M
```

core switch ทำแค่ L2 เพื่อให้ traffic ข้าม VLAN ทุกเส้น (เช่น PC → file server ผ่าน SMB) วิ่งผ่าน policy และ log ของ FortiGate
รายละเอียดและขั้นตอนย้าย gateway: [network-design.md](network-design.md)

## ลำดับการทำงานของ alert

```mermaid
sequenceDiagram
  participant W as Wazuh/Zabbix
  participant A as Action Service
  participant N as NetBox/Zabbix
  participant L as LINE
  participant Q as ExecutionWorker
  participant T as FortiGate/Wazuh AR

  W->>A: POST /alerts/{source} (X-Api-Key)
  A->>A: AlertParser → ActionPolicy.Classify
  A->>N: ข้อมูลเครื่อง, ผู้ใช้, ระบบที่พึ่งพา
  A->>A: ImpactBuilder (LLM เรียบเรียง / template)
  A->>A: insert action_request (unique กันซ้ำ)
  alt tier auto
    A->>Q: enqueue
  else tier approve
    A->>L: Flex ขออนุญาต + ปุ่ม
    L->>A: postback / LIFF + PIN
    A->>A: TryApprove (atomic) → enqueue
  end
  Q->>T: snapshot → ทำ action
  Q->>N: ตรวจผล (Zabbix)
  alt ไม่ผ่าน
    Q->>T: rollback จาก snapshot
  end
  Q->>L: แจ้งผล + ปุ่ม Rollback
```

## สถานะของคำขอ

```mermaid
stateDiagram-v2
  [*] --> pending: tier approve
  [*] --> approved: tier auto
  [*] --> ticket: tier never
  pending --> approved: อนุมัติ
  pending --> rejected: ไม่อนุมัติ
  pending --> expired: หมดเวลา (escalate)
  approved --> running
  running --> done
  running --> failed
  running --> rolled_back: ตรวจผลไม่ผ่าน
  done --> rolled_back: กด Rollback
```

## การตัดสินใจที่สำคัญ

| เรื่อง | เลือก | เหตุผล |
| --- | --- | --- |
| ตัวตรวจจับ | rule ของ Wazuh ไม่ใช่ AI | ransomware เข้ารหัสเสร็จในไม่กี่นาที ต้องเร็วและแน่นอน |
| หน้าที่ของ LLM | เรียบเรียงข้อความเท่านั้น | ตัวเลขผลกระทบต้องมาจากข้อมูลจริง และระบบต้องทำงานได้แม้ LLM ล่ม |
| Rollback ของ FortiGate | snapshot ใน DB แล้ว PUT กลับ | `cfg-save revert` ย้อนด้วยการ reboot |
| ทำ action ใน worker | ตอบ LINE ทันที แล้วทำในคิว | LINE ต้องการ 200 เร็ว ส่วนการตรวจผลใช้เวลา 90 วินาที |
| สั่ง isolate ผ่าน Action Service | ไม่ผูก active response กับ rule ใน Wazuh | ได้ audit, ข้อความผลกระทบ และ rollback ครบทุกครั้ง |
| Routing ข้าม VLAN | FortiGate ไม่ใช่ core switch | ถ้า core route เอง traffic ภายในจะไม่ผ่าน policy, log และการ block ของ Action Service |
| Library | ใช้แค่ Npgsql | ลด supply chain, policy เป็น JSON ใช้ System.Text.Json |
