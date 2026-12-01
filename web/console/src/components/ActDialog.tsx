import { useEffect, useState } from 'react'
import {
  Alert, Button, Dialog, DialogActions, DialogContent, DialogTitle, MenuItem, Stack, TextField, Typography
} from '@mui/material'
import { api, type ActionRequest, type Approver } from '../api'

export type Act = 'approve' | 'reject' | 'rollback'

const titles: Record<Act, string> = { approve: 'อนุมัติ', reject: 'ไม่อนุมัติ', rollback: 'ย้อนกลับ' }

interface Props {
  open: boolean
  act: Act
  request: ActionRequest | null
  approvers: Approver[]
  onClose: () => void
  onDone: (message: string) => void
}

/** ทุก action ใน Console ต้องเลือกผู้อนุมัติและใส่ PIN ของคนนั้น */
export function ActDialog({ open, act, request, approvers, onClose, onDone }: Props) {
  const [approverId, setApproverId] = useState('')
  const [pin, setPin] = useState('')
  const [reason, setReason] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  useEffect(() => {
    if (open) { setPin(''); setReason(''); setError('') }
  }, [open])

  const allowed = approvers.filter(a => request && (a.canApprove.includes('*') || a.canApprove.includes(request.action)))

  const submit = async () => {
    if (!request) return
    setBusy(true); setError('')
    try {
      const d = await api.act(request.id, act, approverId, pin, reason || undefined)
      if (d.ok) { onDone(d.message); onClose() } else setError(d.message)
    } catch (e) {
      setError(e instanceof Error ? e.message : 'เกิดข้อผิดพลาด')
    } finally { setBusy(false) }
  }

  return (
    <Dialog open={open} onClose={busy ? undefined : onClose} fullWidth maxWidth="xs">
      <DialogTitle>{titles[act]}: {request?.title}</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          {act === 'approve' && request && (
            <Alert severity="warning" sx={{ whiteSpace: 'pre-line' }}>{request.impactText}</Alert>
          )}
          <TextField select label="ผู้อนุมัติ" value={approverId} onChange={e => setApproverId(e.target.value)} fullWidth>
            {allowed.map(a => <MenuItem key={a.lineUserId} value={a.lineUserId}>{a.displayName}</MenuItem>)}
          </TextField>
          {allowed.length === 0 && (
            <Typography variant="body2" color="text.secondary">ไม่มีผู้อนุมัติที่มีสิทธิ์กับ action นี้</Typography>
          )}
          <TextField
            label="PIN" type="password" value={pin} onChange={e => setPin(e.target.value)} fullWidth
            slotProps={{ htmlInput: { inputMode: 'numeric', autoComplete: 'one-time-code', maxLength: 12 } }}
          />
          {act === 'reject' && (
            <TextField label="เหตุผล (เช่น false positive)" value={reason} onChange={e => setReason(e.target.value)} fullWidth />
          )}
          {error && <Alert severity="error">{error}</Alert>}
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose} disabled={busy}>ยกเลิก</Button>
        <Button
          variant="contained" color={act === 'approve' ? 'error' : 'primary'}
          onClick={submit} disabled={busy || !approverId || pin.length < 4}
        >
          {busy ? 'กำลังส่ง…' : titles[act]}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
