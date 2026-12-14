import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import axios from 'axios'
import { Link, useSearchParams } from 'react-router-dom'
import { adminApi, errorMessage } from '@/lib/api'
import { PageHeader } from '@/components/admin'
import { Modal } from '@/components/report'
import { SkeletonCard, BusyLabel } from '@/components/ui'
import { money } from '@/components/reportTables'

const BASE = '/api/admin/salary-workflow'

export type Stage = 'creation' | 'review' | 'approval'

interface Summary {
  companyName: string
  periodFrom: string
  periodTo: string
  payrollStatus: string | null
  rows: { currency: string; employeeCount: number; amount: number }[]
  message: string | null
}

const MAX = 140
/** The legacy pages ran a script check in the browser (the server runs the full pattern and answers the same text). */
const LOOKS_LIKE_SCRIPT = /<\s*\/?\s*(script|iframe|object|embed|form|style|svg|img|link|meta|body|base|video|audio)|['"]\s*on\w+\s*=/i
const FAILED = 'Payroll Request submition Failed. Please Try Again'

/**
 * What each of the three legacy pages shows and says. (The approver page has the title of the review page: a copy in the legacy that is kept.)
 * done / rejected are the texts of the legacy "Success!!!" / "Rejected!!!" windows.
 */
const STAGES: Record<Stage, { title: string; label: string; accept: string; acceptPath: string; reject?: { label: string; path: string }; done: string; rejected?: string }> = {
  creation: { title: 'Salary Sheet Summary For Request', label: 'Prior to Request, Please input reason for Requesting in the below comment box', accept: 'Request', acceptPath: 'creation/request', done: 'Payroll Request submitted successfully to Review/Approve' },
  review: { title: 'Salary Sheet Summary For Review', label: 'Prior to Approve/Reject, Please input reason for Approval/Rejection in the below comment box', accept: 'Approve', acceptPath: 'review/approve', reject: { label: 'Reject', path: 'review/reject' }, done: 'Payroll Request submitted successfully to Review/Approve', rejected: 'Payroll Request submitted successfully to Review/Approve' },
  approval: { title: 'Salary Sheet Summary For Review', label: 'Prior to Approve/Reject, Please input reason for Approval/Rejection in the below comment box', accept: 'Approve', acceptPath: 'approval/approve', reject: { label: 'Reject', path: 'approval/reject' }, done: 'Payroll Approved', rejected: 'Payroll Rejected' },
}

/**
 * LEGACY: Member/SalarySheetCreatorReview, SalarySheetReview and SalarySheetApproverView: the payroll summary of a period per currency, with the
 * request / accept / reprocess / approve / reject buttons of the workflow. The report event of the stage (SalaryCreation 24, Reviewer 25, Approver 26) is
 * checked by the API.
 */
/** bare = the page of a report tab (no menu, no Back link: the legacy new tab showed only this page). */
export default function SalaryWorkflow({ stage, bare = false }: { stage: Stage; bare?: boolean }) {
  const cfg = STAGES[stage]
  const qc = useQueryClient()
  const [params] = useSearchParams()
  const from = params.get('from') ?? ''
  const to = params.get('to') ?? ''
  const [remarks, setRemarks] = useState('')
  const [touched, setTouched] = useState(false)               // the legacy buttons are off until the first key is pressed in the box
  const [asking, setAsking] = useState(false)                 // the "Confirmation" window with the comment box
  const [problem, setProblem] = useState('')
  const [result, setResult] = useState<{ ok: boolean; title: string; text: string; detail?: string } | null>(null)

  const summary = useQuery({
    queryKey: ['salary-workflow', stage, from, to], enabled: !!from && !!to, retry: false,
    queryFn: async () => (await adminApi.get<Summary>(`${BASE}/${stage}`, { params: { from, to } })).data,
  })
  useEffect(() => { setRemarks(''); setTouched(false) }, [stage, from, to])

  const act = useMutation({
    mutationFn: async (kind: 'accept' | 'reject') => { await adminApi.post(`${BASE}/${kind === 'accept' ? cfg.acceptPath : cfg.reject!.path}`, { from, to, remarks }); return kind },
    onSuccess: (kind) => { setAsking(false); setRemarks(''); setTouched(false); setResult(kind === 'accept' ? { ok: true, title: 'Success!!!', text: cfg.done } : { ok: true, title: 'Rejected!!!', text: cfg.rejected ?? cfg.done }) },
    onError: (e) => { setAsking(false); setResult({ ok: false, title: 'ERROR!!!', text: FAILED, detail: errorMessage(e) }) },
  })

  /** submitFrom() of the legacy pages: a reject needs a reason, a script is refused. */
  const submit = (kind: 'accept' | 'reject') => {
    if (kind === 'reject' && remarks === '') return setProblem('Reason of reprocess.')
    if (LOOKS_LIKE_SCRIPT.test(remarks)) return setProblem('Great, you entered script.')
    setProblem('')
    act.mutate(kind)
  }
  const left = MAX - remarks.length
  const buttonsOn = touched && left > 0
  const closeResult = () => { setResult(null); void qc.invalidateQueries({ queryKey: ['salary-workflow'] }) }

  const d = summary.data
  const canAct = !!d && d.payrollStatus !== null && d.rows.length > 0
  const noSalary = summary.isError && axios.isAxiosError(summary.error) && summary.error.response?.status === 404

  return (
    <div>
      <PageHeader title={cfg.title} subtitle="Payroll" actions={bare ? undefined : <Link to="/admin/salary-sheet" className="btn-report"><i className="bi bi-arrow-left" /> Back</Link>} />
      {!from || !to ? <div className="alert-info">Choose the period on the {bare ? 'Salary Sheet Report' : <Link to="/admin/salary-sheet" className="underline">Salary Sheet Report</Link>} page first.</div> : null}
      {summary.isLoading && <SkeletonCard />}
      {noSalary && <div className="alert-info">No salary has been processed yet.</div>}
      {summary.isError && !noSalary && <div className="alert-danger" role="alert">{errorMessage(summary.error)}</div>}

      {d && (
        <>
          <div className="mb-4 text-center">
            <h2 className="text-lg font-semibold text-ink">{d.companyName}</h2>
            <p className="text-sm text-muted">{d.periodFrom} – {d.periodTo}</p>
            {d.payrollStatus && <p className="mt-1 text-sm text-ink">Payroll status: <b>{d.payrollStatus}</b></p>}
          </div>

          {d.message && <div className="alert-info mb-4">{d.message}</div>}

          {d.rows.length > 0 && (
            <div className="card relative mb-5 max-w-2xl overflow-x-auto">
              <table className="w-full border-collapse text-sm">
                <thead><tr>{['Currency', 'No. of Employees', 'Amount'].map((h) => <th key={h} scope="col" className="border border-white/40 bg-thead px-3 py-2 text-left font-semibold text-white">{h}</th>)}</tr></thead>
                <tbody className="[&_td]:border [&_td]:border-line [&_td]:px-3 [&_td]:py-2 [&_td]:text-ink">
                  {d.rows.map((r) => <tr key={r.currency} className="even:bg-black/[0.03]"><td>{r.currency}</td><td className="text-right">{r.employeeCount}</td><td className="text-right tabular-nums">{money(r.amount)}</td></tr>)}
                </tbody>
              </table>
            </div>
          )}

          {d.rows.length === 0 && !d.message && <p className="mb-4 text-center text-ink">No Data found for Approve</p>}

          {canAct && (
            <div className="mb-4 text-center text-ink">
              <p className="mb-3">To See Details Salary sheet please go to <b>{bare ? 'Salary Sheet>>Salary Sheet Report' : <Link to="/admin/salary-sheet" className="underline">Salary Sheet&gt;&gt;Salary Sheet Report</Link>}</b> then Select Currency from Currency DropDown and click <b>All Employee Detailed</b></p>
              <p className="mb-3"><strong>To proceed Click Continue</strong></p>
              <button type="button" className="btn-brand" onClick={() => { setProblem(''); setAsking(true) }}>Continue</button>
            </div>
          )}
        </>
      )}

      {asking && (
        <Modal title="Confirmation" onClose={() => setAsking(false)}>
          <div className="space-y-3 p-5">
            <h3 className="text-lg font-semibold text-ink">Confirmation</h3>
            <label htmlFor="wf-remarks" className="form-label">{cfg.label}</label>
            <textarea id="wf-remarks" className="form-control" rows={7} maxLength={MAX} placeholder="Message" aria-describedby="wf-left" value={remarks} onChange={(e) => { setRemarks(e.target.value); setTouched(true); setProblem('') }} />
            <p id="wf-left" className={`text-sm ${left <= 0 ? 'font-semibold text-red-600 dark:text-red-400' : 'text-muted'}`}>{left <= 0 ? 'You have reached the limit' : `${left} characters left`}</p>
            {problem && <div className="alert-danger" role="alert">{problem}</div>}
          </div>
          <div className="flex justify-end gap-2 border-t border-line p-3">
            <button type="button" className="btn-report" onClick={() => setAsking(false)}>Close</button>
            <button aria-busy={act.isPending || undefined} type="button" className="btn-brand" disabled={!buttonsOn || act.isPending} onClick={() => submit('accept')}><BusyLabel busy={act.isPending}>{cfg.accept}</BusyLabel></button>
            {cfg.reject && <button type="button" className="btn-outline text-red-600" disabled={!buttonsOn || act.isPending} onClick={() => submit('reject')}>{cfg.reject.label}</button>}
          </div>
        </Modal>
      )}

      {result && (
        <Modal title={result.title} onClose={closeResult}>
          <div className="p-5" role={result.ok ? 'status' : 'alert'}>
            <h3 className={`mb-2 text-lg font-semibold ${result.ok ? 'text-green-700 dark:text-green-400' : 'text-red-600 dark:text-red-400'}`}>{result.title}</h3>
            <p className="text-ink">{result.text}</p>
            {result.detail && <p className="mt-2 text-sm text-muted">{result.detail}</p>}
          </div>
          <div className="flex justify-end border-t border-line p-3">
            <button type="button" className="btn-report" onClick={closeResult}>Close</button>
          </div>
        </Modal>
      )}
    </div>
  )
}
