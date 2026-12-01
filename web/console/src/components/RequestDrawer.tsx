import { useEffect, useState } from 'react'
import { Box, Button, Chip, Divider, Drawer, IconButton, Stack, Typography } from '@mui/material'
import CloseIcon from '@mui/icons-material/Close'
import { api, actionLabel, fmtTime, statusColor, statusLabel, type ActionRequest, type AuditEntry } from '../api'
import type { Act } from './ActDialog'

interface Props {
  id: string | null
  refreshKey: number
  onClose: () => void
  onAct: (r: ActionRequest, act: Act) => void
}

function Row({ k, v }: { k: string; v: React.ReactNode }) {
  return (
    <Stack direction="row" spacing={2} sx={{ py: 0.5 }}>
      <Typography variant="body2" color="text.secondary" sx={{ width: 110, flex: 'none' }}>{k}</Typography>
      <Typography variant="body2" component="div" sx={{ minWidth: 0, overflowWrap: 'anywhere' }}>{v}</Typography>
    </Stack>
  )
}

export function RequestDrawer({ id, refreshKey, onClose, onAct }: Props) {
  const [data, setData] = useState<{ request: ActionRequest; audit: AuditEntry[] } | null>(null)

  useEffect(() => {
    if (!id) { setData(null); return }
    let live = true
    api.request(id).then(d => { if (live) setData(d) }).catch(() => { if (live) setData(null) })
    return () => { live = false }
  }, [id, refreshKey])

  const r = data?.request
  return (
    <Drawer anchor="right" open={!!id} onClose={onClose} slotProps={{ paper: { sx: { width: { xs: '100%', sm: 520 } } } }}>
      <Box sx={{ p: 2.5 }}>
        <Stack direction="row" sx={{ alignItems: 'flex-start', justifyContent: 'space-between', mb: 1 }}>
          <Typography variant="h6" sx={{ pr: 2 }}>{r?.title ?? 'กำลังโหลด…'}</Typography>
          <IconButton onClick={onClose} aria-label="ปิด"><CloseIcon /></IconButton>
        </Stack>
        {r && (
          <>
            <Stack direction="row" spacing={1} sx={{ mb: 2, flexWrap: 'wrap' }}>
              <Chip size="small" color={statusColor[r.status]} label={statusLabel[r.status]} />
              <Chip size="small" variant="outlined" label={r.tier} />
              {r.requirePin && <Chip size="small" variant="outlined" label="ต้องใช้ PIN" />}
            </Stack>

            <Typography variant="subtitle2" sx={{ mb: 0.5 }}>ผลกระทบ</Typography>
            <Typography variant="body2" sx={{ whiteSpace: 'pre-line', bgcolor: 'background.default', p: 1.5, borderRadius: 1, mb: 2 }}>
              {r.impactText}
            </Typography>

            <Row k="Action" v={actionLabel[r.action] ?? r.action} />
            <Row k="เป้าหมาย" v={r.target} />
            <Row k="ที่มา" v={`${r.source} · ${r.sourceRef}`} />
            <Row k="สร้างเมื่อ" v={fmtTime(r.createdAt)} />
            <Row k="หมดอายุ" v={fmtTime(r.expiresAt)} />
            <Row k="ผู้อนุมัติ" v={r.approvedBy ? `${r.approvedBy} · ${fmtTime(r.approvedAt)}` : '-'} />
            <Row k="ตรวจผล" v={r.verifyChecks.length ? r.verifyChecks.join(', ') : '-'} />
            <Row k="ย้อนกลับ" v={r.reversible ? (r.hasSnapshot ? 'ได้ (มี snapshot)' : 'ได้') : 'ไม่ได้'} />
            {Object.keys(r.params).length > 0 && (
              <Row k="Params" v={<Box component="pre" sx={{ m: 0, fontSize: 12, whiteSpace: 'pre-wrap' }}>{JSON.stringify(r.params, null, 2)}</Box>} />
            )}
            {r.result != null && (
              <Row k="ผลลัพธ์" v={<Box component="pre" sx={{ m: 0, fontSize: 12, whiteSpace: 'pre-wrap' }}>{JSON.stringify(r.result, null, 2)}</Box>} />
            )}

            <Stack direction="row" spacing={1} sx={{ my: 2 }}>
              {r.status === 'pending' && <>
                <Button variant="contained" color="error" onClick={() => onAct(r, 'approve')}>อนุมัติ</Button>
                <Button variant="outlined" onClick={() => onAct(r, 'reject')}>ไม่อนุมัติ</Button>
              </>}
              {r.status === 'done' && r.reversible && (
                <Button variant="outlined" color="warning" onClick={() => onAct(r, 'rollback')}>Rollback</Button>
              )}
            </Stack>

            <Divider sx={{ my: 2 }} />
            <Typography variant="subtitle2" sx={{ mb: 1 }}>Audit log</Typography>
            {data!.audit.map(a => (
              <Stack key={a.id} direction="row" spacing={1.5} sx={{ py: 0.5, borderBottom: '1px dashed', borderColor: 'divider' }}>
                <Typography variant="caption" color="text.secondary" sx={{ width: 96, flex: 'none' }}>{fmtTime(a.at)}</Typography>
                <Typography variant="body2" sx={{ minWidth: 0 }}><b>{a.actor}</b> {a.event}</Typography>
              </Stack>
            ))}
          </>
        )}
      </Box>
    </Drawer>
  )
}
