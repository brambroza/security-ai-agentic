# ออกแบบ network: core switch L2 + FortiGate เป็น gateway

**หลัก:** core switch ส่งทุก VLAN เป็น trunk ไปที่ FortiGate และไม่ route เอง FortiGate เป็น gateway ของทุก VLAN
traffic ข้าม VLAN ทุกเส้นจึงผ่าน policy, ถูก log เข้า Wazuh และถูก block ได้จาก Action Service

| VLAN | ชื่อ | Gateway (FortiGate) | หมายเหตุ |
| --- | --- | --- | --- |
| 10 | Users | 10.0.10.1/24 | เปิด port isolation ที่ access switch |
| 20 | Servers | 10.0.20.1/24 | file server, ERP, DB |
| 50 | Backup | 10.0.50.1/24 | รับเฉพาะ backup traffic จาก VLAN 20 |
| 99 | Management | 10.0.99.1/24 | Wazuh, Zabbix, Action Service, IP จัดการของ switch |

> ตัวอย่างในเอกสารอื่นของ repo ใช้ 10.0.0.x เป็น Management ให้ปรับตามหน้างานจริง

## 1. ก่อนย้าย: วัดว่า FortiGate รับไหว

traffic ภายใน (PC ↔ file server, backup) จะย้ายมาวิ่งผ่าน FortiGate ทั้งหมด

1. ให้ Zabbix เก็บ traffic ของ interface VLAN บน core switch อย่างน้อย 1 สัปดาห์ ดูค่าสูงสุดช่วงเช้าและช่วง backup
2. เทียบกับ spec ของรุ่น FortiGate ที่ลูกค้าใช้ โดยดูค่า throughput **ตอนเปิด IPS / Application Control** (ไม่ใช่ firewall throughput เปล่า)
3. ถ้าใกล้เพดาน: ไม่เปิด UTM กับ policy backup (VLAN 20 → 50) หรือวางแผนเปลี่ยนรุ่น
4. ใช้ LACP 2 เส้นขึ้นไประหว่าง core กับ FortiGate เพื่อให้มี bandwidth และสำรองกันได้

## 2. Config FortiGate

```
config system interface
    edit "agg-core"
        set vdom "root"
        set type aggregate
        set member "port1" "port2"
        set lacp-mode active
        set description "trunk to core switch"
    next
    edit "vlan10-users"
        set vdom "root"
        set interface "agg-core"
        set vlanid 10
        set ip 10.0.10.1 255.255.255.0
        set allowaccess ping
        set role lan
        set status down
    next
    edit "vlan20-servers"
        set vdom "root"
        set interface "agg-core"
        set vlanid 20
        set ip 10.0.20.1 255.255.255.0
        set allowaccess ping
        set role lan
        set status down
    next
end
```

ทำแบบเดียวกันกับ VLAN 50 และ 99 ตั้ง `status down` ไว้ก่อน แล้วค่อยเปิดตอนย้ายจริง

DHCP: ถ้ามี DHCP server เดิม (เช่น AD) ให้ relay ไปหา

```
config system interface
    edit "vlan10-users"
        set dhcp-relay-service enable
        set dhcp-relay-ip "10.0.20.5"
    next
end
```

Policy ข้าม VLAN: เปิดเฉพาะ flow ที่จำเป็น (เช่น Users → Servers เฉพาะ SMB/ERP, Servers → Backup เฉพาะพอร์ต backup, Management → ทุก VLAN สำหรับ agent/SNMP) ทุก policy ต้อง `set logtraffic all` และปิดท้ายด้วย deny ระหว่าง VLAN

## 3. Config core switch (ตัวอย่าง Cisco IOS)

```
! trunk ไป FortiGate
interface range GigabitEthernet1/0/47 - 48
 channel-group 1 mode active
!
interface Port-channel1
 switchport mode trunk
 switchport trunk allowed vlan 10,20,50,99
!
! IP สำหรับจัดการ switch เอง
interface Vlan99
 ip address 10.0.99.2 255.255.255.0
!
! หลังย้ายครบทุก VLAN
no ip routing
ip default-gateway 10.0.99.1
```

ยี่ห้ออื่น (HPE Aruba, Huawei, Ruijie) ใช้หลักเดียวกัน: LACP trunk, ปิด SVI ของ VLAN ที่ย้าย, ปิด routing, ตั้ง default gateway ของตัว switch

Access switch ฝั่ง VLAN 10: เปิด port isolation ให้ PC คุยกันเองไม่ได้ (Cisco: `switchport protected` บนพอร์ต user)
เพราะ traffic ใน VLAN เดียวกันไม่ผ่าน FortiGate จึงเป็นทางที่ ransomware ใช้ลามจาก PC ไป PC

## 4. ขั้นตอนย้าย (ทีละ VLAN)

ทำนอกเวลางาน เริ่มจาก VLAN ที่กระทบน้อยที่สุด แล้วค่อยไป Servers เป็นอันดับท้าย

| ขั้น | ทำอะไร | ตรวจ |
| --- | --- | --- |
| 1 | backup config ของ core switch และ FortiGate (Oxidized) | มีไฟล์ล่าสุด |
| 2 | ต่อ LACP trunk, ตรวจว่า port-channel up | `show etherchannel summary` |
| 3 | core: `interface Vlan10` → `shutdown` | |
| 4 | FortiGate: `vlan10-users` → `set status up` | ping 10.0.10.1 จาก PC |
| 5 | ทดสอบ: PC ได้ IP จาก DHCP, เข้า file server, ERP, internet | log ขึ้นใน FortiGate และ Wazuh |
| 6 | ไม่ผ่านภายใน 15 นาที → ย้อนกลับ: FortiGate `status down`, core `no shutdown` | ใช้งานได้เหมือนเดิม |
| 7 | ผ่านแล้ว ทำ VLAN ถัดไป | |
| 8 | ครบทุก VLAN: `no ip routing` บน core, ตั้ง default gateway | Zabbix ยังเห็น switch |

หลังย้าย: PC บางเครื่องจำ MAC ของ gateway เดิมไว้ ถ้าเข้าเน็ตไม่ได้ให้ `arp -d *` หรือรอ ARP หมดอายุ

## 5. หลังย้าย

- Zabbix: เพิ่ม monitor CPU, session และ bandwidth ของ `agg-core` บน FortiGate ตั้ง trigger ที่ 80%
- ทดสอบตาม `tests/detection` อีกรอบ โดยเฉพาะขั้นที่ใช้ SMB ข้ามเครื่อง (R2) และ block IP ภายใน
- อัปเดต NetBox: gateway และ VLAN ใหม่
