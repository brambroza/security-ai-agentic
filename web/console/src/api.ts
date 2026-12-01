export type Status =
  | 'pending' | 'approved' | 'running' | 'done' | 'failed'
  | 'rejected' | 'expired' | 'rolled_back' | 'ticket'

export interface ActionRequest {
  id: string
  createdAt: string
  source: string
  sourceRef: string
  action: string
  tier: 'auto' | 'approve' | 'never'
  target: string
  title: string
  status: Status
  requirePin: boolean
  reversible: boolean
  ttlHours: number | null
  verifyChecks: string[]
  expiresAt: string | null
  approvedBy: string | null
  approvedAt: string | null
  impactText: string
  params: Record<string, string>
  impact: unknown
  result: unknown
  hasSnapshot: boolean
}

export interface AuditEntry {
  id: number
  at: string
  requestId: string | null
  actor: string
  event: string
  detail: string
}

export interface Approver {
  lineUserId: string
  displayName: string
  canApprove: string[]
}

export interface Decision {
  ok: boolean
  message: string
}

const KEY = 'console-key'

export class AuthError extends Error {}

export const consoleKey = {
  get: () => { try { return sessionStorage.getItem(KEY) ?? '' } catch { return '' } },
  set: (v: string) => { try { sessionStorage.setItem(KEY, v) } catch { /* ignore */ } },
  clear: () => { try { sessionStorage.removeItem(KEY) } catch { /* ignore */ } }
}

async function call<T>(path: string, init?: RequestInit): Promise<T> {
  const res = await fetch(path, {
    ...init,
    headers: { 'Content-Type': 'application/json', 'X-Console-Key': consoleKey.get(), ...init?.headers }
  })
  if (res.status === 401) throw new AuthError('ต้องใส่ Console key')
  const body = await res.json().catch(() => ({}))
  if (!res.ok && !('message' in body)) throw new Error(`HTTP ${res.status}`)
  return body as T
}

export const api = {
  summary: () => call<{ since: string; counts: Record<string, number> }>('/api/summary'),
  requests: (status?: string) =>
    call<ActionRequest[]>(`/api/requests?limit=200${status ? `&status=${encodeURIComponent(status)}` : ''}`),
  request: (id: string) => call<{ request: ActionRequest; audit: AuditEntry[] }>(`/api/requests/${id}`),
  audit: () => call<AuditEntry[]>('/api/audit?limit=300'),
  approvers: () => call<Approver[]>('/api/approvers'),
  act: (id: string, act: 'approve' | 'reject' | 'rollback', approverId: string, pin: string, reason?: string) =>
    call<Decision>(`/api/requests/${id}/${act}`, {
      method: 'POST',
      body: JSON.stringify({ approverId, pin, reason })
    }),
  proposeFwPolicy: (p: { policyId: string; changes: unknown; reason: string; proposedBy: string; verify: string[] }) =>
    call<ActionRequest & { message?: string }>('/api/proposals/fw-policy', { method: 'POST', body: JSON.stringify(p) })
}

export const statusLabel: Record<Status, string> = {
  pending: 'รออนุมัติ',
  approved: 'อนุมัติแล้ว',
  running: 'กำลังทำ',
  done: 'สำเร็จ',
  failed: 'ไม่สำเร็จ',
  rejected: 'ไม่อนุมัติ',
  expired: 'หมดเวลา',
  rolled_back: 'ย้อนกลับแล้ว',
  ticket: 'ให้คนจัดการ'
}

export const statusColor: Record<Status, 'error' | 'success' | 'warning' | 'default' | 'info'> = {
  pending: 'error',
  approved: 'info',
  running: 'warning',
  done: 'success',
  failed: 'error',
  rejected: 'default',
  expired: 'default',
  rolled_back: 'warning',
  ticket: 'default'
}

export const actionLabel: Record<string, string> = {
  block_external_ip: 'Drop IP ภายนอก',
  block_internal_ip: 'Block IP ภายใน',
  isolate_host: 'Isolate เครื่อง',
  restart_service: 'Restart service',
  change_fw_policy: 'แก้ FW policy'
}

export const fmtTime = (iso: string | null) =>
  iso ? new Date(iso).toLocaleString('th-TH', { dateStyle: 'short', timeStyle: 'short' }) : '-'
