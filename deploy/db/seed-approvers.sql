-- ผู้อนุมัติ: line_user_id ดูได้จาก log ของ webhook หรือ LINE Developers
-- สร้าง pin_hash ด้วย:  docker compose run --rm actionsvc hash-pin 482913
-- can_approve: ชื่อ action หรือ '*' = ทุก action
insert into approver (line_user_id, display_name, pin_hash, can_approve) values
  ('U00000000000000000000000000000001', 'Shift (GO Along)', null, '{*}'),
  ('U00000000000000000000000000000002', 'IT โรงงาน', null, '{isolate_host,block_internal_ip,restart_service}')
on conflict (line_user_id) do nothing;
-- หลังได้ hash แล้ว:
-- update approver set pin_hash = 'pbkdf2$210000$...' where line_user_id = 'U...';
