import { useState } from 'react'
import { Alert, Box, Button, Paper, Stack, TextField, Typography } from '@mui/material'
import { api } from '../api'

const sample = `{
  "action": "deny",
  "comments": "ปิดชั่วคราวระหว่างตรวจสอบ"
}`

/** เสนอแก้ FortiGate policy → กลายเป็นคำขอที่ต้องอนุมัติด้วย PIN เสมอ และมี snapshot ให้ rollback */
export function ProposalForm({ onCreated }: { onCreated: (msg: string) => void }) {
  const [policyId, setPolicyId] = useState('')
  const [changes, setChanges] = useState(sample)
  const [reason, setReason] = useState('')
  const [by, setBy] = useState('')
  const [verify, setVerify] = useState('zabbix:ERP-01')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  let parsed: unknown = null
  let jsonError = ''
  try { parsed = JSON.parse(changes) } catch { jsonError = 'JSON ไม่ถูกต้อง' }

  const submit = async () => {
    setBusy(true); setError('')
    try {
      const r = await api.proposeFwPolicy({
        policyId: policyId.trim(), changes: parsed, reason, proposedBy: by,
        verify: verify.split(',').map(s => s.trim()).filter(Boolean)
      })
      if ('id' in r && r.id) { onCreated(`ส่งคำขอแล้ว: ${r.title}`); setPolicyId(''); setReason('') }
      else setError(r.message ?? 'สร้างคำขอไม่สำเร็จ')
    } catch (e) { setError(e instanceof Error ? e.message : 'เกิดข้อผิดพลาด') }
    finally { setBusy(false) }
  }

  return (
    <Paper sx={{ p: 2.5, maxWidth: 760 }}>
      <Typography variant="h6" sx={{ mb: 0.5 }}>เสนอแก้ FortiGate policy</Typography>
      <Typography variant="body2" color="text.secondary" sx={{ mb: 2 }}>
        ระบบจะเก็บ snapshot ของ policy เดิมก่อนแก้ ส่งขออนุญาตทาง LINE (ต้องใช้ PIN) และตรวจผลด้วย Zabbix หลังแก้ ถ้าไม่ผ่านจะย้อนกลับเอง
      </Typography>
      <Stack spacing={2}>
        <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
          <TextField label="Policy ID" value={policyId} onChange={e => setPolicyId(e.target.value)} sx={{ width: { sm: 160 } }} />
          <TextField label="ผู้เสนอ" value={by} onChange={e => setBy(e.target.value)} fullWidth />
        </Stack>
        <TextField label="เหตุผล" value={reason} onChange={e => setReason(e.target.value)} fullWidth />
        <TextField
          label="ค่าที่จะเปลี่ยน (JSON ของ FortiOS REST API)" value={changes} onChange={e => setChanges(e.target.value)}
          multiline minRows={6} fullWidth error={!!jsonError} helperText={jsonError || 'เฉพาะ field ที่ต้องการเปลี่ยน'}
          slotProps={{ htmlInput: { style: { fontFamily: 'ui-monospace, monospace', fontSize: 13 } } }}
        />
        <TextField label="ตรวจผลหลังแก้ (คั่นด้วย comma)" value={verify} onChange={e => setVerify(e.target.value)} fullWidth />
        {error && <Alert severity="error">{error}</Alert>}
        <Box>
          <Button variant="contained" onClick={submit}
            disabled={busy || !policyId.trim() || !reason.trim() || !by.trim() || !!jsonError}>
            {busy ? 'กำลังส่ง…' : 'ส่งขออนุญาต'}
          </Button>
        </Box>
      </Stack>
    </Paper>
  )
}
