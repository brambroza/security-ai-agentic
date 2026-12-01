import { useCallback, useEffect, useState } from 'react'
import {
  Alert, AppBar, Box, Button, Chip, Dialog, DialogActions, DialogContent, DialogTitle, Paper, Snackbar, Stack,
  Tab, Table, TableBody, TableCell, TableContainer, TableHead, TableRow, Tabs, TextField, Toolbar, Typography
} from '@mui/material'
import {
  api, AuthError, actionLabel, consoleKey, fmtTime, statusColor, statusLabel,
  type ActionRequest, type Approver, type AuditEntry
} from './api'
import { ActDialog, type Act } from './components/ActDialog'
import { RequestDrawer } from './components/RequestDrawer'
import { ProposalForm } from './components/ProposalForm'

const filters: { key: string; label: string }[] = [
  { key: '', label: 'ทั้งหมด' },
  { key: 'pending', label: 'รออนุมัติ' },
  { key: 'done', label: 'สำเร็จ' },
  { key: 'failed', label: 'ไม่สำเร็จ' },
  { key: 'rolled_back', label: 'ย้อนกลับ' },
  { key: 'expired', label: 'หมดเวลา' }
]

function Kpi({ label, value, alarm }: { label: string; value: number; alarm?: boolean }) {
  return (
    <Paper sx={{ p: 2, flex: '1 1 150px' }}>
      <Typography variant="body2" color="text.secondary">{label}</Typography>
      <Typography variant="h5" color={alarm && value > 0 ? 'error' : 'text.primary'} sx={{ fontVariantNumeric: 'tabular-nums' }}>
        {value}
      </Typography>
    </Paper>
  )
}

export default function App() {
  const [tab, setTab] = useState(0)
  const [filter, setFilter] = useState('')
  const [rows, setRows] = useState<ActionRequest[]>([])
  const [counts, setCounts] = useState<Record<string, number>>({})
  const [audit, setAudit] = useState<AuditEntry[]>([])
  const [approvers, setApprovers] = useState<Approver[]>([])
  const [needKey, setNeedKey] = useState(!consoleKey.get())
  const [keyInput, setKeyInput] = useState('')
  const [selected, setSelected] = useState<string | null>(null)
  const [act, setAct] = useState<{ r: ActionRequest; act: Act } | null>(null)
  const [toast, setToast] = useState('')
  const [error, setError] = useState('')
  const [tick, setTick] = useState(0)

  const load = useCallback(async () => {
    if (!consoleKey.get()) return
    try {
      const [list, sum, aud, apv] = await Promise.all([api.requests(filter), api.summary(), api.audit(), api.approvers()])
      setRows(list); setCounts(sum.counts); setAudit(aud); setApprovers(apv); setError('')
    } catch (e) {
      if (e instanceof AuthError) { consoleKey.clear(); setNeedKey(true) }
      else setError('เชื่อมต่อ Action Service ไม่ได้')
    }
  }, [filter])

  useEffect(() => {
    load()
    const t = setInterval(load, 10_000)
    return () => clearInterval(t)
  }, [load, tick])

  const c = (k: string) => counts[k] ?? 0
  const done = (msg: string) => { setToast(msg); setTick(x => x + 1) }

  return (
    <Box sx={{ minHeight: '100vh' }}>
      <AppBar position="sticky">
        <Toolbar sx={{ gap: 2 }}>
          <Typography variant="h6" sx={{ flex: 1 }}>Action Console</Typography>
          <Typography variant="body2" color="text.secondary" sx={{ display: { xs: 'none', sm: 'block' } }}>
            Security AI Agentic · GO Along
          </Typography>
          <Button size="small" onClick={() => { consoleKey.clear(); setNeedKey(true) }}>ออกจากระบบ</Button>
        </Toolbar>
      </AppBar>

      <Box sx={{ p: { xs: 2, md: 3 }, maxWidth: 1240, mx: 'auto' }}>
        {error && <Alert severity="error" sx={{ mb: 2 }}>{error}</Alert>}

        <Stack direction="row" sx={{ gap: 1.5, flexWrap: 'wrap', mb: 3 }}>
          <Kpi label="รออนุมัติ" value={c('pending')} alarm />
          <Kpi label="สำเร็จ (24 ชม.)" value={c('done')} />
          <Kpi label="ไม่สำเร็จ" value={c('failed')} alarm />
          <Kpi label="ย้อนกลับ" value={c('rolled_back')} />
          <Kpi label="หมดเวลา" value={c('expired')} alarm />
        </Stack>

        <Tabs value={tab} onChange={(_, v) => setTab(v)} sx={{ mb: 2 }} variant="scrollable" allowScrollButtonsMobile>
          <Tab label="คำขอ" />
          <Tab label="Audit log" />
          <Tab label="ผู้อนุมัติ" />
          <Tab label="เสนอแก้ policy" />
        </Tabs>

        {tab === 0 && (
          <>
            <Stack direction="row" sx={{ gap: 1, flexWrap: 'wrap', mb: 2 }}>
              {filters.map(f => (
                <Chip key={f.key} label={f.label} clickable
                  color={filter === f.key ? 'primary' : 'default'} variant={filter === f.key ? 'filled' : 'outlined'}
                  onClick={() => setFilter(f.key)} />
              ))}
            </Stack>
            <TableContainer component={Paper}>
              <Table size="small">
                <TableHead>
                  <TableRow>
                    <TableCell>เวลา</TableCell><TableCell>Action</TableCell><TableCell>เป้าหมาย</TableCell>
                    <TableCell>ระดับ</TableCell><TableCell>สถานะ</TableCell><TableCell>โดย</TableCell>
                  </TableRow>
                </TableHead>
                <TableBody>
                  {rows.length === 0 && (
                    <TableRow><TableCell colSpan={6} sx={{ color: 'text.secondary', py: 4, textAlign: 'center' }}>
                      ยังไม่มีรายการ
                    </TableCell></TableRow>
                  )}
                  {rows.map(r => (
                    <TableRow key={r.id} hover onClick={() => setSelected(r.id)} sx={{ cursor: 'pointer' }}>
                      <TableCell sx={{ whiteSpace: 'nowrap' }}>{fmtTime(r.createdAt)}</TableCell>
                      <TableCell>{actionLabel[r.action] ?? r.action}</TableCell>
                      <TableCell>{r.title}</TableCell>
                      <TableCell><Chip size="small" variant="outlined" label={r.tier} /></TableCell>
                      <TableCell><Chip size="small" color={statusColor[r.status]} label={statusLabel[r.status]} /></TableCell>
                      <TableCell>{r.approvedBy ?? '-'}</TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            </TableContainer>
          </>
        )}

        {tab === 1 && (
          <TableContainer component={Paper}>
            <Table size="small">
              <TableHead><TableRow><TableCell>เวลา</TableCell><TableCell>ผู้กระทำ</TableCell><TableCell>เหตุการณ์</TableCell><TableCell>รายละเอียด</TableCell></TableRow></TableHead>
              <TableBody>
                {audit.map(a => (
                  <TableRow key={a.id} hover onClick={() => a.requestId && setSelected(a.requestId)} sx={{ cursor: a.requestId ? 'pointer' : 'default' }}>
                    <TableCell sx={{ whiteSpace: 'nowrap' }}>{fmtTime(a.at)}</TableCell>
                    <TableCell>{a.actor}</TableCell>
                    <TableCell>{a.event}</TableCell>
                    <TableCell sx={{ fontFamily: 'ui-monospace, monospace', fontSize: 12, overflowWrap: 'anywhere' }}>{a.detail}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </TableContainer>
        )}

        {tab === 2 && (
          <TableContainer component={Paper}>
            <Table size="small">
              <TableHead><TableRow><TableCell>ชื่อ</TableCell><TableCell>LINE userId</TableCell><TableCell>อนุมัติได้</TableCell></TableRow></TableHead>
              <TableBody>
                {approvers.map(a => (
                  <TableRow key={a.lineUserId}>
                    <TableCell>{a.displayName}</TableCell>
                    <TableCell sx={{ fontFamily: 'ui-monospace, monospace', fontSize: 12 }}>{a.lineUserId}</TableCell>
                    <TableCell>{a.canApprove.map(x => <Chip key={x} size="small" variant="outlined" label={actionLabel[x] ?? x} sx={{ mr: 0.5, mb: 0.5 }} />)}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
            <Typography variant="body2" color="text.secondary" sx={{ p: 2 }}>
              เพิ่มหรือแก้ผู้อนุมัติได้ที่ตาราง approver ในฐานข้อมูล (ดู deploy/db/seed-approvers.sql)
            </Typography>
          </TableContainer>
        )}

        {tab === 3 && <ProposalForm onCreated={done} />}
      </Box>

      <RequestDrawer id={selected} refreshKey={tick} onClose={() => setSelected(null)} onAct={(r, a) => setAct({ r, act: a })} />
      <ActDialog open={!!act} act={act?.act ?? 'approve'} request={act?.r ?? null} approvers={approvers}
        onClose={() => setAct(null)} onDone={done} />

      <Dialog open={needKey}>
        <DialogTitle>เข้าสู่ Action Console</DialogTitle>
        <DialogContent>
          <Typography variant="body2" color="text.secondary" sx={{ mb: 2 }}>ใส่ Console key (ค่า Console__ApiKey ของ Action Service)</Typography>
          <TextField autoFocus fullWidth type="password" label="Console key" value={keyInput} onChange={e => setKeyInput(e.target.value)}
            onKeyDown={e => { if (e.key === 'Enter' && keyInput) { consoleKey.set(keyInput); setNeedKey(false); setTick(x => x + 1) } }} />
        </DialogContent>
        <DialogActions>
          <Button variant="contained" disabled={!keyInput}
            onClick={() => { consoleKey.set(keyInput); setNeedKey(false); setTick(x => x + 1) }}>เข้าสู่ระบบ</Button>
        </DialogActions>
      </Dialog>

      <Snackbar open={!!toast} autoHideDuration={4000} onClose={() => setToast('')} message={toast} />
    </Box>
  )
}
