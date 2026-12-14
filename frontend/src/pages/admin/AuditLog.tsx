import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { FlashBar, PageHeader, useFlash } from '@/components/admin'
import { Field, SkeletonCard, BusyLabel } from '@/components/ui'
import { NoRecord } from '@/components/reportTables'

const BASE = '/api/admin/audit-log-report'

interface Report {
  status: 'ok' | 'noRecord' | 'awaitingApproval'
  approved: boolean
  message: string | null
  changeColumns: string[] | null
  changeRows: { sn: number; code: string; name: string; cells: ({ original: string; new: string } | null)[] }[] | null
  tabs: { name: string; columns: string[]; rows: string[][] }[] | null
}
interface Comment { comment: string; commentsTime: string; userName: string; status: boolean }
interface Access { menuSelect: boolean; createSelect: boolean; updateSelect: boolean; deleteSelect: boolean }

const th = 'border border-white/40 bg-thead px-2.5 py-1.5 text-left font-semibold text-white whitespace-nowrap'
const td = 'border border-line px-2.5 py-1.5 text-ink whitespace-nowrap'

const fmt = (iso: string) => {
  const d = new Date(iso)
  const h = d.getHours() % 12 || 12
  return `${d.toLocaleString('en-US', { month: 'short' })} ${String(d.getDate()).padStart(2, '0')},${d.getFullYear()} at ${h}:${String(d.getMinutes()).padStart(2, '0')}${d.getHours() < 12 ? 'AM' : 'PM'}`
}

/** LEGACY: Member/AuditLogReport.aspx ("Change Report", menu ChangeReport 30): changed (M) or new (A) employees of a month, approve, comments. */
export default function AuditLog() {
  const qc = useQueryClient()
  const { flash, ok, fail } = useFlash()
  const [sel, setSel] = useState({ eventType: 'M', incomeYear: '', month: '' })
  const [run, setRun] = useState<typeof sel | null>(null)
  const [tab, setTab] = useState(0)
  const [text, setText] = useState('')
  const [approvedNow, setApprovedNow] = useState(false)       // legacy: after Approve the action area is hidden; the report is NOT reloaded

  const years = useQuery({ queryKey: ['audit-years'], queryFn: async () => (await adminApi.get<string[]>(`${BASE}/income-years`)).data })
  const months = useQuery({ queryKey: ['audit-months'], queryFn: async () => (await adminApi.get<string[]>(`${BASE}/months`)).data })
  const access = useQuery({ queryKey: ['audit-access'], queryFn: async () => (await adminApi.get<Access>(`${BASE}/access-info`)).data })

  const report = useQuery({ queryKey: ['audit-report', run], enabled: !!run, retry: false, queryFn: async () => (await adminApi.get<Report>(`${BASE}/report`, { params: run })).data })
  const comments = useQuery({ queryKey: ['audit-comments', run], enabled: !!run, retry: false, queryFn: async () => (await adminApi.get<Comment[]>(`${BASE}/comments`, { params: run })).data })

  const approve = useMutation({
    mutationFn: async () => (await adminApi.post(`${BASE}/approve`, run)).data,
    onSuccess: () => { ok('Report Approved'); setApprovedNow(true) }, onError: fail,
  })
  const addComment = useMutation({
    mutationFn: async () => (await adminApi.post(`${BASE}/comments`, { ...run, comment: text || undefined })).data,
    onSuccess: () => { ok('Success'); setText(''); void qc.invalidateQueries({ queryKey: ['audit-comments'] }) }, onError: fail,
  })

  const canWrite = !!(access.data?.createSelect || access.data?.updateSelect)
  const r = report.data
  // legacy getReport callback: no record -> nothing else; approved (archive) -> comments only; live rows or the current month ("NotApprove") -> comments + the Approve / Add Comments area
  const showComments = !!r && r.status !== 'noRecord'
  const showActions = showComments && !r!.approved && !approvedNow
  const reset = () => { setRun(null); setSel({ eventType: 'M', incomeYear: '', month: '' }); setTab(0); setText(''); setApprovedNow(false) }

  return (
    <div>
      <PageHeader title="Change Report" subtitle="Reports" />
      <FlashBar flash={flash} />
      <form onSubmit={(e) => { e.preventDefault(); if (sel.incomeYear && sel.month) { setRun({ ...sel }); setTab(0); setApprovedNow(false) } }} className="card mb-5 grid gap-x-4 p-4 sm:grid-cols-4">
        <Field label="Report" htmlFor="al-type">
          <select id="al-type" className="form-control" value={sel.eventType} onChange={(e) => setSel({ ...sel, eventType: e.target.value })}>
            <option value="M">Changed employees</option><option value="A">New employees</option>
          </select>
        </Field>
        <Field label="Income Year" htmlFor="al-year">
          <select id="al-year" className="form-control" value={sel.incomeYear} onChange={(e) => setSel({ ...sel, incomeYear: e.target.value })}>
            <option value="">— Select —</option>{years.data?.map((y) => <option key={y}>{y}</option>)}
          </select>
        </Field>
        <Field label="Month" htmlFor="al-month">
          <select id="al-month" className="form-control" value={sel.month} onChange={(e) => setSel({ ...sel, month: e.target.value })}>
            <option value="">— Select —</option>{months.data?.map((m) => <option key={m}>{m}</option>)}
          </select>
        </Field>
        <div className="flex items-end pb-4"><button aria-busy={report.isFetching || undefined} className="btn-report" disabled={!sel.incomeYear || !sel.month || report.isFetching}><BusyLabel busy={report.isFetching}>{'Show'}</BusyLabel></button><button type="button" className="btn-reset ml-2" onClick={reset}><i className="bi bi-arrow-counterclockwise" aria-hidden="true" /> Reset Report</button></div>
      </form>

      {report.error && <div className="alert-danger mb-4" role="alert">{(report.error as { response?: { data?: { message?: string } } }).response?.data?.message ?? 'Could not load the report.'}</div>}
      {r && r.status !== 'ok' && (r.status === 'noRecord' ? <NoRecord message={r.message} /> : <div className="alert-info mb-4" role="status">{r.message}</div>)}

      {r?.status === 'ok' && (
        <div className="mb-5">
          <div className="mb-3 flex flex-wrap items-center gap-3">
            <span role="status" className={r.approved ? 'alert-success' : 'alert-info'}>{r.approved ? 'Approved' : 'Awaiting approval'}</span>
          </div>

          {r.changeRows && r.changeColumns && (
            <div className="card relative overflow-x-auto" tabIndex={0} role="region" aria-label="Changed employee details (scrollable)">
              <table className="w-full min-w-max border-collapse text-sm">
                <thead><tr><th scope="col" className={th}>SN</th><th scope="col" className={th}>Code</th><th scope="col" className={th}>Name</th>{r.changeColumns.map((c) => <th key={c} scope="col" className={th}>{c}</th>)}</tr></thead>
                <tbody>
                  {r.changeRows.map((row) => (
                    <tr key={row.code} className="even:bg-black/[0.03]">
                      <td className={td}>{row.sn}</td><td className={td}>{row.code}</td><td className={td}>{row.name}</td>
                      {row.cells.map((c, i) => <td key={i} className={td} title={c ? `Was: ${c.original}` : ''}>{c ? <>{c.new} <span className="text-xs text-muted">(was {c.original || '—'})</span></> : ''}</td>)}
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}

          {r.tabs && (
            <>
              <div className="mb-3 flex flex-wrap gap-2">
                {r.tabs.map((t, i) => <button key={t.name} type="button" aria-pressed={i === tab} className={i === tab ? "btn-brand" : "btn-outline"} onClick={() => setTab(i)}>{t.name}</button>)}
              </div>
              {r.tabs[tab] && (
                <div className="card relative overflow-x-auto" tabIndex={0} role="region" aria-label={`${r.tabs[tab].name} (scrollable)`}>
                  <table className="w-full min-w-max border-collapse text-sm">
                    <thead><tr>{r.tabs[tab].columns.filter((c) => c !== 'Select all').map((c) => <th key={c} scope="col" className={th}>{c}</th>)}</tr></thead>
                    <tbody>
                      {r.tabs[tab].rows.map((row, i) => (
                        <tr key={i} className="even:bg-black/[0.03]">{(r.tabs![tab].columns[0] === 'Select all' ? row.slice(1) : row).map((v, j) => <td key={j} className={td}>{v}</td>)}</tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </>
          )}
        </div>
      )}

      {showComments && (
        <div className="card p-4">
          <h2 className="mb-3 text-base font-semibold text-ink">Comments</h2>
          {comments.isLoading ? <SkeletonCard lines={2} label="Loading comments…" /> : comments.data?.length ? (
            <ul className="mb-4 space-y-2">
              {comments.data.map((c, i) => (
                <li key={i} className={`rounded-lg border border-line px-3 py-2 text-sm ${c.status ? 'bg-brand-soft' : ''}`}>
                  <p className="font-bold text-ink">{c.userName}</p>
                  <p className="text-xs text-muted">{fmt(c.commentsTime)}</p>
                  <p className="text-ink">{c.comment}</p>
                </li>
              ))}
            </ul>
          ) : <p className="mb-4 text-sm text-muted">No comments yet.</p>}

          {showActions && (
            <div>
              <Field label="Comments" htmlFor="al-comment">
                <textarea placeholder="Comment" id="al-comment" className="form-control" rows={3} maxLength={300} value={text} onChange={(e) => setText(e.target.value)} />
              </Field>
              <div className="flex justify-center gap-3">
                <button aria-busy={approve.isPending || undefined} type="button" className="btn-brand" disabled={!canWrite || approve.isPending} onClick={() => approve.mutate()}><BusyLabel busy={approve.isPending}>{'Approve'}</BusyLabel></button>
                <button aria-busy={addComment.isPending || undefined} type="button" className="btn-brand" disabled={!canWrite || addComment.isPending} onClick={() => addComment.mutate()}><BusyLabel busy={addComment.isPending}>{'Add Comments'}</BusyLabel></button>
              </div>
            </div>
          )}
        </div>
      )}
    </div>
  )
}
