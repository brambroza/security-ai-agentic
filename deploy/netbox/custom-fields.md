# NetBox custom fields ที่ Action Service ใช้

สร้างที่ Customization → Custom Fields แล้วเลือก Object type = `dcim | device`

| Name | Type | ใช้ทำอะไร | ตัวอย่าง |
| --- | --- | --- | --- |
| `criticality` | Selection (low, medium, high, critical) | ระดับความสำคัญในข้อความผลกระทบ | high |
| `users_count` | Integer | จำนวนผู้ใช้ที่ได้รับผลกระทบ | 25 |
| `business_services` | Text (คั่นด้วย comma) | ระบบงานที่เครื่องนี้ให้บริการ | Shared drive บัญชี, Shared drive คลัง |
| `owner` | Text | ผู้รับผิดชอบฝั่งลูกค้า | คุณสมศรี (บัญชี) |
| `depends_on` | Text (คั่นด้วย comma) | เครื่องที่เครื่องนี้ต้องพึ่ง | FS-01, DB-01 |

ทุกเครื่องที่อาจถูก isolate ต้องมี IP ใน IPAM ที่ assign กับ interface ของ device
ไม่อย่างนั้น Action Service จะหาไม่เจอ และจะบังคับให้ขออนุมัติทุกครั้ง (`unknown_asset_tier`)

API token: ใช้ token แบบ read-only ก็พอ
