-- security-ai-agentic: schema สำหรับ PostgreSQL 15+ (ทดสอบกับ 16/17)
create extension if not exists pgcrypto;   -- gen_random_uuid() (PG13+ มีในตัวแล้ว แต่ใส่ไว้เพื่อความเข้ากันได้)

create table if not exists action_request (
  id            uuid primary key default gen_random_uuid(),
  created_at    timestamptz not null default now(),
  source        text not null,                     -- wazuh | zabbix | console
  source_ref    text not null,                     -- alert id / event id
  action        text not null,
  tier          text not null check (tier in ('auto','approve','never')),
  target        text not null,                     -- IP / agent id / host / policy id
  title         text not null,
  params        jsonb not null default '{}',
  verify_checks text[] not null default '{}',
  require_pin   boolean not null default false,
  reversible    boolean not null default true,
  ttl_hours     integer,
  impact        jsonb not null default '{}',       -- facts จาก NetBox/Zabbix + alert summary
  impact_text   text not null default '',          -- ข้อความภาษาไทยที่ส่งใน LINE
  status        text not null check (status in
                ('pending','approved','running','done','failed','rejected','expired','rolled_back','ticket')),
  expires_at    timestamptz,
  approved_by   text,
  approved_at   timestamptz,
  snapshot      jsonb,                             -- ค่าก่อนแก้ ใช้ rollback
  result        jsonb,
  unique (source, source_ref, action)              -- alert ซ้ำไม่สร้างคำขอซ้ำ
);
create index if not exists ix_request_status_exp on action_request (status, expires_at);
create index if not exists ix_request_created on action_request (created_at desc);
create index if not exists ix_request_action_created on action_request (action, created_at);

create table if not exists approver (
  line_user_id  text primary key,                  -- LINE userId (Uxxxxxxxx)
  display_name  text not null,
  pin_hash      text,                              -- ได้จาก: dotnet ActionService.dll hash-pin <PIN>
  can_approve   text[] not null default '{}'       -- ชื่อ action หรือ '*'
);

create table if not exists block_ttl (
  ip          inet primary key,
  request_id  uuid references action_request(id),
  expires_at  timestamptz not null
);
create index if not exists ix_block_ttl_exp on block_ttl (expires_at);

create table if not exists audit_log (
  id          bigserial primary key,
  at          timestamptz not null default now(),
  request_id  uuid references action_request(id),
  actor       text not null,                       -- system | ชื่อผู้อนุมัติ | LINE userId
  event       text not null,                       -- created, notified, approved, running, executed, verified, done, rolled_back ...
  detail      jsonb not null default '{}'
);
create index if not exists ix_audit_request on audit_log (request_id, id desc);

-- audit_log เพิ่มได้อย่างเดียว ห้ามแก้หรือลบ
create or replace function audit_log_readonly() returns trigger language plpgsql as $$
begin
  raise exception 'audit_log is append-only';
end $$;
drop trigger if exists trg_audit_log_readonly on audit_log;
create trigger trg_audit_log_readonly before update or delete on audit_log
  for each row execute function audit_log_readonly();
