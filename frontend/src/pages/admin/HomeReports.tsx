import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { adminApi, errorMessage } from '@/lib/api'
import { BusyLabel, SkeletonCard } from '@/components/ui'
import { Modal, PdfFrame, apiMessage, printPdf } from '@/components/report'
import { PdfListWindow } from '@/components/pdfList'
import { EmployeePicker, type Emp } from '@/components/employeePicker'
import { PrintJobsPanel, jobFromResponse, usePrintJobs } from '@/components/printJobs'

const HOME = '/api/admin/home-reports'

interface Filters {
  incomeYears: string[]
  pfYears: { pfYear: string }[]
  months: { value: number; text: string }[]
  departments: string[]
  costCenters: { costcenterName: string; costcenterCode: string }[]
  empCategories: string[]
}
interface Access { action: string | null; reportSelect: boolean }

type Scope = 1 | 2 | 3 | 4 | 5
type Kind = 'payslip' | 'details' | 'investment' | 'taxYearly' | 'taxMonthly' | 'salaryCertificate' | 'pf' | 'cost'
/** The name of each report in the title of the preview window and of its PDF frame (WCAG 2.4.6: not only "Report preview"). */
const KIND_NAMES: Record<Kind, string> = { payslip: 'Payslip', details: 'Employee Details', investment: 'Investment', taxYearly: 'Yearly Tax Computation', taxMonthly: 'Monthly Tax Computation', salaryCertificate: 'Salary Certificate', pf: 'PF Report', cost: 'Cost to the Company' }

const SCOPES: { value: Scope; label: string }[] = [
  { value: 1, label: 'Single Employee' },
  { value: 2, label: 'All Employee' },
  { value: 3, label: 'Department' },
  { value: 4, label: 'Costcenter' },
  { value: 5, label: 'Employee Category' },
]

/** The report buttons of Member/Employer.aspx, in the legacy order. `action` is the WebEvents.ActionName the role must be allowed to select. */
const REPORTS: { kind: Kind | 'pdfs'; action: string; label: (month: string, year: string) => string }[] = [
  { kind: 'payslip', action: 'Payslip', label: (m) => `Payslip with bank transfer details for the month of ${m}` },
  { kind: 'details', action: 'Employee Details', label: () => 'Employee details' },
  { kind: 'investment', action: 'Investment', label: (_m, y) => `Investment Notification Letter for the income year in ${y}` },
  { kind: 'taxYearly', action: 'Yearly Tax Computation', label: (_m, y) => `Tax Computation for the  income year in ${y}` },
  { kind: 'taxMonthly', action: 'Monthly Tax Computation', label: (m) => `Tax Computation for the  Month of ${m}` },
  { kind: 'salaryCertificate', action: 'Salary Certificate', label: (_m, y) => `Salary Certificate for the income year in ${y}` },
  { kind: 'pf', action: 'PF Report', label: () => 'PF  Reports' },
  { kind: 'cost', action: 'Cost to the Company', label: (m) => `Reimbursement of Expense Claims Payment: for the month of ${m}` },
  { kind: 'pdfs', action: 'PDF Report', label: () => 'Others  Reports' },
]

interface Ctx { year: string; pfYear: string; month: string; scope: Record<string, unknown> }

/** What a report button calls: the PDF of one employee, the employees of a scope, the one-PDF print of a scope (all under api/admin/home-reports). */
const CFG: Record<Kind, {
  pdf: string; single: (c: Ctx, code: string) => Record<string, unknown>
  list: string; listParams: (c: Ctx) => Record<string, unknown>; listCode: (row: Record<string, string>) => string
  printPdf: string; file: string
}> = {
  payslip: {
    pdf: 'payslip.pdf', single: (c, code) => ({ incomeYear: c.year, month: c.month, empCode: code }),
    list: 'payslip/employees', listParams: (c) => ({ incomeYear: c.year, month: c.month, ...c.scope }), listCode: (r) => r.employeeCode,
    printPdf: 'payslip/print.pdf', file: 'payslip',
  },
  details: {
    pdf: 'employee-details.pdf', single: (_c, code) => ({ empCode: code }),
    list: 'employees', listParams: (c) => c.scope, listCode: (r) => r.code,
    printPdf: 'employee-details/print.pdf', file: 'employee-details',
  },
  investment: {
    pdf: 'investment.pdf', single: (c, code) => ({ incomeYear: c.year, empCode: code }),
    list: 'investment/employees', listParams: (c) => ({ incomeYear: c.year, ...c.scope }), listCode: (r) => r.employeeCode,
    printPdf: 'investment/print.pdf', file: 'investment-letter',
  },
  taxYearly: {
    pdf: 'tax-yearly.pdf', single: (c, code) => ({ incomeYear: c.year, empCode: code }),
    list: 'tax-yearly/employees', listParams: (c) => ({ incomeYear: c.year, ...c.scope }), listCode: (r) => r.employeeCode,
    printPdf: 'tax-yearly/print.pdf', file: 'tax-computation-yearly',
  },
  taxMonthly: {
    pdf: 'tax-monthly.pdf', single: (c, code) => ({ incomeYear: c.year, month: c.month, empCode: code }),
    list: 'tax-monthly/employees', listParams: (c) => ({ incomeYear: c.year, month: c.month, ...c.scope }), listCode: (r) => r.employeeCode,
    printPdf: 'tax-monthly/print.pdf', file: 'tax-computation-monthly',
  },
  salaryCertificate: {
    pdf: 'salary-certificate.pdf', single: (c, code) => ({ incomeYear: c.year, empCode: code }),
    list: 'salary-certificate/employees', listParams: (c) => ({ incomeYear: c.year, ...c.scope }), listCode: (r) => r.employeeCode,
    printPdf: 'salary-certificate/print.pdf', file: 'salary-certificate',
  },
  pf: {
    pdf: 'pf-certificate.pdf', single: (c, code) => ({ pfYear: c.pfYear, month: c.month, empCode: code }),
    list: 'pf-certificate/employees', listParams: (c) => ({ pfYear: c.pfYear, month: c.month, ...c.scope }), listCode: (r) => r.employeeCode,
    printPdf: 'pf-certificate/print.pdf', file: 'pf-certificate',
  },
  cost: {
    pdf: 'cost-to-the-company.pdf', single: (c, code) => ({ incomeYear: c.year, month: c.month, empCode: code }),
    list: 'cost-to-the-company/employees', listParams: (c) => ({ incomeYear: c.year, month: c.month, ...c.scope }), listCode: (r) => r.employeeCode,
    printPdf: 'cost-to-the-company/print.pdf', file: 'cost-to-the-company',
  },
}

/**
 * LEGACY: Member/Employer.aspx + Scripts/employeer.js (the admin home). 1) choose who (single employee / all / department / costcenter /
 * category), 2) income year + month, 3) press a report button (shown only when the role may select it), 4) the report opens in a window, one
 * employee per page; "Print HTML" prints every employee of the choice. Single employee: the code box looks the employee up when you leave it,
 * "Add Employee" opens the picker.
 */
export default function HomeReports() {
  const filters = useQuery({ queryKey: ['home-filters'], queryFn: async () => (await adminApi.get<Filters>(`${HOME}/filters`)).data })
  const access = useQuery({ queryKey: ['home-access'], queryFn: async () => (await adminApi.get<Access[]>('/api/admin/reports/access')).data })

  const [scope, setScope] = useState<Scope | null>(null)
  const [code, setCode] = useState('')
  const [who, setWho] = useState('')
  const [year, setYear] = useState('')
  const [pfYear, setPfYear] = useState('')
  const [month, setMonth] = useState('')
  const [dept, setDept] = useState('')
  const [cc, setCc] = useState('')
  const [cat, setCat] = useState('')
  const [notice, setNotice] = useState('')
  const [picker, setPicker] = useState<Emp[] | null>(null)
  const [others, setOthers] = useState<string | null>(null)
  const [busy, setBusy] = useState('')
  const [viewer, setViewer] = useState<{ kind: Kind; codes: string[]; page: number; message?: string } | null>(null)
  const [pdf, setPdf] = useState<{ blob: Blob; url: string } | null>(null)
  const [loading, setLoading] = useState(false)
  const [previewMessage, setPreviewMessage] = useState('')
  const printJobs = usePrintJobs()
  const frame = useRef<HTMLIFrameElement>(null)

  const f = filters.data
  const monthText = f?.months.find((m) => String(m.value) === month)?.text ?? ''
  // the drop-downs start on their first item, as the legacy DropDownLists
  useEffect(() => {
    if (!f) return
    setYear((v) => v || f.incomeYears[0] || '')
    setPfYear((v) => v || f.pfYears?.[0]?.pfYear || '')
    setMonth((v) => v || (f.months[0] ? String(f.months[0].value) : ''))
    setDept((v) => v || f.departments[0] || '')
    setCc((v) => v || f.costCenters[0]?.costcenterCode || '')
    setCat((v) => v || f.empCategories[0] || '')
  }, [f])

  const allowed = (action: string) => access.data?.some((a) => a.action === action && a.reportSelect) ?? false
  const visible = REPORTS.filter((r) => allowed(r.action))

  const value = scope === 3 ? dept : scope === 4 ? cc : scope === 5 ? cat : ''
  const scopeParams = { type: scope ?? 2, ...(scope && scope >= 3 ? { value } : {}) }
  const ctx: Ctx = { year, pfYear, month, scope: scopeParams }

  function choose(s: Scope) { setScope(s); setCode(''); setWho(''); setNotice('') }

  async function lookup() {
    if (!code.trim()) return
    try {
      const d = (await adminApi.get<{ employeeCode: string; employeeName: string; employeeDesignation: string }>(`${HOME}/employee/${encodeURIComponent(code.trim())}`)).data
      setWho(`${d.employeeCode}, ${d.employeeName}, ${d.employeeDesignation}`)
    } catch { setWho('not found'); setCode('') }
  }

  async function openPicker() {
    setCode(''); setWho('')
    try { setPicker((await adminApi.get<Emp[]>(`${HOME}/employees`, { params: { type: 1 } })).data) }
    catch (e) { setNotice(await apiMessage(e)) }
  }

  async function run(kind: Kind | 'pdfs') {
    setNotice('')
    // "Others  Reports": the list of the PDF files of ONE employee (the legacy needed the employee code, whatever the selection)
    if (kind === 'pdfs') {
      if (!code.trim()) return setNotice('Select an employee first')
      return setOthers(code.trim())
    }
    if (scope === null) return setNotice('Select report type.')
    if (scope === 1) {
      if (!code.trim()) return setNotice('Select an employee first')
      return open({ kind, codes: [code.trim()], page: 1 })
    }
    setBusy(kind)
    try {
      const cfg = CFG[kind]
      const codes = (await adminApi.get<Record<string, string>[]>(`${HOME}/${cfg.list}`, { params: cfg.listParams(ctx) })).data.map(cfg.listCode)
      open({ kind, codes, page: 1 })
    } catch (e) {
      // the legacy opened the window with the message in it
      setViewer({ kind, codes: [], page: 1, message: await apiMessage(e) })
    } finally { setBusy('') }
  }

  function open(v: { kind: Kind; codes: string[]; page: number }) { setViewer(v) }

  // one employee per page: load the PDF of the current page — the preview is the very file that is saved and printed
  useEffect(() => {
    setPdf(null); setPreviewMessage('')
    if (!viewer || viewer.codes.length === 0) return
    let cancelled = false
    let made: string | null = null
    setLoading(true)
    const empCode = viewer.codes[viewer.page - 1]
    const cfg = CFG[viewer.kind]
    adminApi.get<Blob>(`${HOME}/${cfg.pdf}`, { params: cfg.single(ctx, empCode), responseType: 'blob' })
      .then((r) => { if (cancelled) return; made = URL.createObjectURL(r.data); setPdf({ blob: r.data, url: made }) })
      .catch(async (e) => { if (!cancelled) setPreviewMessage(await apiMessage(e)) })
      .finally(() => { if (!cancelled) setLoading(false) })
    return () => { cancelled = true; if (made) URL.revokeObjectURL(made) }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [viewer?.kind, viewer?.page, viewer?.codes])

  async function printAll() {
    if (!viewer) return
    setBusy('print')
    try {
      if (scope === 1 && pdf) return printPdf(pdf.blob)
      const cfg = CFG[viewer.kind]
      const r = await adminApi.get<Blob>(`${HOME}/${cfg.printPdf}`, { params: cfg.listParams(ctx), responseType: 'blob' })
      // L9: a big print (202) is made on the server; the panel below shows its progress and the Download button
      const job = await jobFromResponse(r.status, r.data)
      if (job) printJobs.add(job)
      else printPdf(r.data)
    } catch (e) { setPreviewMessage(await apiMessage(e)) } finally { setBusy('') }
  }

  function savePdf() {
    if (!viewer || !pdf) return
    const a = document.createElement('a')
    a.href = pdf.url
    a.download = `${CFG[viewer.kind].file}-${viewer.codes[viewer.page - 1]}.pdf`
    a.click()
  }

  const row = 'mb-3 grid items-center gap-2 sm:grid-cols-[10rem_1fr]'
  const pages = viewer?.codes.length ?? 0

  return (
    <div className="card p-4">
      <h2 className="sr-only">Reports</h2>

      <fieldset className="mb-4">
        <legend className="mb-2 text-sm font-semibold text-ink">Select</legend>
        <div className="flex flex-wrap gap-x-6 gap-y-2">
          {SCOPES.map((s) => (
            <label key={s.value} className="flex items-center gap-2 text-sm text-ink">
              <input type="radio" name="selectEmployee" checked={scope === s.value} onChange={() => choose(s.value)} /> {s.label}
            </label>
          ))}
        </div>
      </fieldset>

      {scope === 1 && (
        <div className="mb-3">
          <div className={row}>
            <label htmlFor="hr-code" className="text-sm text-ink">Select Employee</label>
            <div className="flex flex-wrap items-center gap-2">
              <input placeholder="Employee code" id="hr-code" className="form-control max-w-xs" value={code} onChange={(e) => { setCode(e.target.value); setWho('') }} onBlur={lookup} />
              <button type="button" className="btn-report" onClick={openPicker}>Add Employee</button>
            </div>
          </div>
          {who && <p className="mb-3 text-sm text-muted" role="status">{who}</p>}
        </div>
      )}

      <div className={row}>
        <label htmlFor="hr-year" className="text-sm text-ink">Income Year:</label>
        <select id="hr-year" className="form-control max-w-xs" value={year} onChange={(e) => setYear(e.target.value)}>{f?.incomeYears.map((y) => <option key={y}>{y}</option>)}</select>
      </div>
      {allowed('PF Report') && (
        <div className={row}>
          <label htmlFor="hr-pfyear" className="text-sm text-ink">PF Year:</label>
          <select id="hr-pfyear" className="form-control max-w-xs" value={pfYear} onChange={(e) => setPfYear(e.target.value)}>{f?.pfYears?.map((p) => <option key={p.pfYear}>{p.pfYear}</option>)}</select>
        </div>
      )}
      <div className={row}>
        <label htmlFor="hr-month" className="text-sm text-ink">Month:</label>
        <select id="hr-month" className="form-control max-w-xs" value={month} onChange={(e) => setMonth(e.target.value)}>{f?.months.map((m) => <option key={m.value} value={m.value}>{m.text}</option>)}</select>
      </div>
      {scope === 3 && (
        <div className={row}>
          <label htmlFor="hr-dept" className="text-sm text-ink">Dept:</label>
          <select id="hr-dept" className="form-control" value={dept} onChange={(e) => setDept(e.target.value)}>{f?.departments.map((d) => <option key={d}>{d}</option>)}</select>
        </div>
      )}
      {scope === 4 && (
        <div className={row}>
          <label htmlFor="hr-cc" className="text-sm text-ink">Costcenter:</label>
          <select id="hr-cc" className="form-control" value={cc} onChange={(e) => setCc(e.target.value)}>{f?.costCenters.map((c) => <option key={c.costcenterCode} value={c.costcenterCode}>{c.costcenterName}</option>)}</select>
        </div>
      )}
      {scope === 5 && (
        <div className={row}>
          <label htmlFor="hr-cat" className="text-sm text-ink">EmployeeCategory:</label>
          <select id="hr-cat" className="form-control" value={cat} onChange={(e) => setCat(e.target.value)}>{f?.empCategories.map((c) => <option key={c}>{c}</option>)}</select>
        </div>
      )}

      {(filters.error || access.error) && <div className="alert-danger mb-3" role="alert">{errorMessage(filters.error ?? access.error)}</div>}
      {notice && <div className="alert-danger mb-3" role="alert">{notice}</div>}

      {/* w-fit: the column is as wide as the longest button; every button fills it, so all have that one width */}
      <div className="flex w-fit max-w-full flex-col gap-2">
        {access.isLoading && <SkeletonCard lines={2} />}
        {visible.map((r) => (
          <button key={r.kind} type="button" className="btn-report w-full px-8 py-1.5" disabled={busy === r.kind} aria-busy={busy === r.kind || undefined} onClick={() => run(r.kind)}>
            <BusyLabel busy={busy === r.kind}>{r.label(monthText, year)}</BusyLabel>
          </button>
        ))}
        {access.data && visible.length === 0 && <p className="text-sm text-muted">Your role has no report to select here.</p>}
      </div>

      {!viewer && <PrintJobsPanel {...printJobs} />}

      {others && <PdfListWindow api={adminApi} listUrl={`${HOME}/pdfs`} params={{ empCode: others }} fileUrl={(id) => `${HOME}/pdfs/${id}/file`} title="Others Reports" onClose={() => setOthers(null)} />}

      {picker && <EmployeePicker employees={picker} onClose={() => setPicker(null)} onChoose={(p) => { setCode(p.code); setWho(`${p.ename}, ${p.desig}, ${p.dept}`); setPicker(null) }} />}

      {viewer && (
        <Modal title={`${KIND_NAMES[viewer.kind]} report preview`} wide onClose={() => setViewer(null)}>
          <div className="flex flex-wrap gap-2 border-b border-line p-3">
            <button type="button" className="btn-report" onClick={() => setViewer(null)}>Close</button>
            {pdf && <button type="button" className="btn-report" onClick={savePdf}>Save as PDF</button>}
            {pdf && <button type="button" className="btn-report" onClick={() => frame.current?.contentWindow?.print()}>Print</button>}
            {pages > 0 && scope !== 1 && <button type="button" className="btn-report" disabled={busy === 'print'} aria-busy={busy === 'print' || undefined} onClick={printAll}><BusyLabel busy={busy === 'print'}>Print all pages</BusyLabel></button>}
          </div>
          {printJobs.jobs.length > 0 && <div className="border-b border-line px-3 pb-3"><PrintJobsPanel {...printJobs} /></div>}
          <div className="min-h-0 flex-1 overflow-auto p-3" role="region" aria-label="Report" tabIndex={0}>
            {viewer.message && <div className="alert-info" role="status">{viewer.message}</div>}
            {previewMessage && <div className="alert-info" role="status">{previewMessage}</div>}
            {loading && <SkeletonCard lines={10} label="Loading report…" />}
            {!viewer.message && pdf && (
              <PdfFrame frameRef={frame} url={pdf.url} title={`${KIND_NAMES[viewer.kind]} report preview (PDF)`} />
            )}
          </div>
          {pages > 1 && (
            <nav aria-label="Report pages" className="flex flex-wrap items-center justify-center gap-2 border-t border-line p-3 text-sm">
              <button type="button" className="btn-report px-3 py-1" disabled={viewer.page <= 1} onClick={() => setViewer({ ...viewer, page: viewer.page - 1 })}>Previous</button>
              <span className="text-ink" aria-live="polite">Page {viewer.page} of {pages}</span>
              <button type="button" className="btn-report px-3 py-1" disabled={viewer.page >= pages} onClick={() => setViewer({ ...viewer, page: viewer.page + 1 })}>Next</button>
            </nav>
          )}
          {/* the end of the window: Tab leaves the PDF frame onto this button, so the focus never falls out of the window */}
          <div className="flex justify-end border-t border-line p-3"><button type="button" className="btn-report" onClick={() => setViewer(null)}>Close</button></div>
        </Modal>
      )}
    </div>
  )
}
