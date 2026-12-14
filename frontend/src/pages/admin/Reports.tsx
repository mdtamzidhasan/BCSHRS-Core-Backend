import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import axios from 'axios'
import { Link, useParams, useSearchParams } from 'react-router-dom'
import { adminApi, errorMessage } from '@/lib/api'
import { PageHeader } from '@/components/admin'
import { EmployeePicker, type Emp } from '@/components/employeePicker'
import { apiMessage } from '@/components/report'
import { openReportTab, REPORT_NAMES } from '@/lib/reportTab'
import { usePrintFit } from '@/lib/printFit'
import { Field, SkeletonCard, SkeletonTable } from '@/components/ui'
import {
  HierarchyTable, NoRecord, Section50Table, SalarySheetTable, VerticalTable,
  type HierarchyReport, type SalarySheet, type Section50, type VerticalReport,
} from '@/components/reportTables'

const BASE = '/api/admin/reports'

interface ReportAccess { webReportId: number; reportSelect: boolean }
interface CurrentMonth { currentDate: string; label: string; noOfMonth: number }
interface Division { divisionName: string; divisionCode: string }
interface Location { branchName: string; branchCode: string }
interface CostCenter { costcenterName: string; costcenterCode: string }

/** Session["reportId"] of the legacy: the report id of the last salary sheet button pressed in this sign-in. */
const REPORT_ID_KEY = 'bcshrs.lastReportId'
const rememberReportId = (id: string) => { try { sessionStorage.setItem(REPORT_ID_KEY, id) } catch { /* no storage: the cost-center vertical report then says it failed, as the legacy did without a session value */ } }
const lastReportId = () => { try { return sessionStorage.getItem(REPORT_ID_KEY) } catch { return null } }

type Need = 'empCode' | 'costCenter' | 'location' | 'division' | 'currency' | 'empCat' | 'incomeYear'

/** One button of the legacy selection page: the report event that gates it, the endpoint it opens and the filters it uses. */
interface ReportButton { key: string; label: string; event: number; endpoint: string; reportId?: number; needs: Need[]; required?: Need[]; page?: string }

const BUTTONS: ReportButton[] = [
  { key: 'single', label: 'Single Employee Detailed', event: 10, endpoint: 'salary-sheet', reportId: 1, needs: ['empCode'], required: ['empCode'] },
  { key: 'all', label: 'All Employee Detailed', event: 11, endpoint: 'salary-sheet', reportId: 2, needs: ['currency'] },
  { key: 'cc', label: 'Cost Center Detailed', event: 12, endpoint: 'cc', needs: ['costCenter', 'currency'] },
  { key: 'ccs', label: 'Cost Center Summary', event: 13, endpoint: 'salary-sheet', reportId: 4, needs: ['currency'] },
  { key: 'loc', label: 'Location Wise Detailed', event: 14, endpoint: 'salary-sheet', reportId: 5, needs: ['location', 'empCat'], required: ['location'] },
  { key: 'locs', label: 'Location Wise Summary', event: 15, endpoint: 'salary-sheet', reportId: 6, needs: ['empCat'] },
  { key: 'div', label: 'Division Wise Detailed', event: 16, endpoint: 'salary-sheet', reportId: 7, needs: ['division', 'empCat'], required: ['division'] },
  { key: 'local', label: 'Local Staff Detailed', event: 17, endpoint: 'salary-sheet', reportId: 8, needs: ['empCat'] },
  { key: 'expat', label: 'Expatriate Staff Detailed', event: 18, endpoint: 'salary-sheet', reportId: 9, needs: ['empCat'] },
  { key: 'seg', label: 'All Employee (Segregated Tax)', event: 23, endpoint: 'salary-sheet', reportId: 11, needs: ['empCat'] },
  { key: 'loccc', label: 'Location Cost Center Summary', event: 22, endpoint: 'location-costcenter-summary', needs: ['empCat'] },
  { key: 'vcc', label: 'Vertical Cost Center Summary', event: 20, endpoint: 'vertical-cost-center-summary', needs: [] },
  { key: 'vemp', label: 'Vertical Employee Salary Sheet', event: 21, endpoint: 'vertical-employee', needs: [] },
  { key: 's50', label: 'Section 50', event: 19, endpoint: 'section-50', needs: ['incomeYear'] },
  { key: 'wf-create', label: 'Salary Creation', event: 24, endpoint: '', needs: [], page: 'creation' },
  { key: 'wf-review', label: 'Salary Review', event: 25, endpoint: '', needs: [], page: 'review' },
  { key: 'wf-approve', label: 'Salary Approval', event: 26, endpoint: '', needs: [], page: 'approval' },
]

/** How the report buttons are shown: grouped cards, each with an icon and one line saying what the report is. */
const CARD: Record<string, { icon: string; hint: string }> = {
  single: { icon: 'bi-person', hint: 'Salary sheet of one employee' },
  all: { icon: 'bi-people', hint: 'Every employee, one line each' },
  cc: { icon: 'bi-diagram-3', hint: 'Employees of a cost center' },
  loc: { icon: 'bi-geo-alt', hint: 'Employees of a location' },
  div: { icon: 'bi-building', hint: 'Employees of a division' },
  local: { icon: 'bi-person-badge', hint: 'Local staff only' },
  expat: { icon: 'bi-globe2', hint: 'Expatriate staff only' },
  ccs: { icon: 'bi-pie-chart', hint: 'Totals per cost center' },
  locs: { icon: 'bi-bar-chart', hint: 'Totals per location' },
  loccc: { icon: 'bi-grid-3x3-gap', hint: 'Locations with their cost centers' },
  vcc: { icon: 'bi-layout-text-sidebar', hint: 'Cost centers, salary heads down the page' },
  vemp: { icon: 'bi-person-lines-fill', hint: 'Employees, salary heads down the page' },
  seg: { icon: 'bi-receipt', hint: 'All employees with the tax split' },
  s50: { icon: 'bi-file-earmark-text', hint: 'Section 50 report of an income year' },
  'wf-create': { icon: 'bi-plus-circle', hint: 'Send the payroll for review' },
  'wf-review': { icon: 'bi-clipboard-check', hint: 'Accept or reprocess the payroll' },
  'wf-approve': { icon: 'bi-check2-circle', hint: 'Approve or reject the payroll' },
}
const GROUPS: { title: string; keys: string[] }[] = [
  { title: 'Detailed salary sheets', keys: ['single', 'all', 'cc', 'loc', 'div', 'local', 'expat'] },
  { title: 'Summaries', keys: ['ccs', 'locs', 'loccc'] },
  { title: 'Vertical and tax', keys: ['vcc', 'vemp', 'seg', 's50'] },
  { title: 'Payroll workflow', keys: ['wf-create', 'wf-review', 'wf-approve'] },
]

/** "2016-06-01T00:00:00" -> "2016-06" (the value of a month input). */
const toMonthInput = (iso?: string) => (iso ? iso.slice(0, 7) : '')

/**
 * LEGACY: Member/SalarySheetReport.aspx (menu SalarySheet 33): the fields in the legacy order — Select Employee + Add Employee (only when the role may select the single-employee report), Income Year and
 * Period (from -to- to), Employee Category with the two check boxes (Sorted Salary Sheet, Group Item Salary Sheet), Cost Center (first item "Select All"), Location, Division, Currency — then a button per
 * report. Every list starts on its first item, as the legacy drop-downs did (no blank item except Cost Center's "Select All"). A button is enabled only when the role has that report event
 * (GET reports/access); the API checks the event again when the report is opened.
 */
export default function SalarySheetReport() {
  const [f, setF] = useState({ from: '', to: '', empCode: '', costCenter: '', location: '', division: '', currency: '', empCat: '', incomeYear: '', sortOrder: false, groupItem: false })
  const [err, setErr] = useState('')
  const [who, setWho] = useState('')
  const [picker, setPicker] = useState<Emp[] | null>(null)

  const list = <T,>(key: string, path: string) => useQuery({ queryKey: ['rep', key], queryFn: async () => (await adminApi.get<T[]>(`${BASE}/${path}`)).data })
  const access = useQuery({ queryKey: ['rep', 'access'], queryFn: async () => (await adminApi.get<ReportAccess[]>(`${BASE}/access`)).data })
  const month = useQuery({
    queryKey: ['rep', 'month'], retry: false,
    queryFn: async () => (await adminApi.get<CurrentMonth>(`${BASE}/filters/current-month`)).data,
  })
  const years = list<string>('years', 'filters/income-years')
  const divisions = list<Division>('divisions', 'filters/divisions')
  const locations = list<Location>('locations', 'filters/locations')
  const costCenters = list<CostCenter>('cc', 'filters/cost-centers')
  const cats = list<string>('cats', 'filters/emp-categories')
  const currencies = useQuery({
    queryKey: ['rep', 'currencies'], retry: false,
    queryFn: async () => (await adminApi.get<string[]>(`${BASE}/filters/currencies`)).data,
  })

  // The legacy page filled both date boxes with the latest salary month and every drop-down started on its first item.
  useEffect(() => {
    if (month.data) setF((s) => ({ ...s, from: s.from || toMonthInput(month.data.currentDate), to: s.to || toMonthInput(month.data.currentDate) }))
  }, [month.data])
  useEffect(() => { if (years.data?.length) setF((s) => ({ ...s, incomeYear: s.incomeYear || years.data[0] })) }, [years.data])
  useEffect(() => { if (cats.data?.length) setF((s) => ({ ...s, empCat: s.empCat || cats.data[0] })) }, [cats.data])
  useEffect(() => { if (locations.data?.length) setF((s) => ({ ...s, location: s.location || locations.data[0].branchCode })) }, [locations.data])
  useEffect(() => { if (divisions.data?.length) setF((s) => ({ ...s, division: s.division || divisions.data[0].divisionCode })) }, [divisions.data])
  useEffect(() => { if (currencies.data?.length) setF((s) => ({ ...s, currency: s.currency || currencies.data[0] })) }, [currencies.data])

  const allowed = (event: number) => access.data?.some((a) => a.webReportId === event && a.reportSelect) ?? false
  const noSalary = month.isError && axios.isAxiosError(month.error) && month.error.response?.status === 404

  /** The code box looks the employee up when you leave it (the legacy blur): "code, name, designation", else "not found" and the box is cleared. */
  async function lookup() {
    if (!f.empCode.trim()) return
    try {
      const d = (await adminApi.get<{ employeeCode: string; employeeName: string; employeeDesignation: string }>(`/api/admin/home-reports/employee/${encodeURIComponent(f.empCode.trim())}`)).data
      setWho(`${d.employeeCode}, ${d.employeeName}, ${d.employeeDesignation}`)
    } catch { setWho('not found'); setF((s) => ({ ...s, empCode: '' })) }
  }

  /** "Add Employee": the legacy window with the DataTables list of every employee (the same list as the admin home page). */
  async function openPicker() {
    setF((s) => ({ ...s, empCode: '' })); setWho('')
    try { setPicker((await adminApi.get<Emp[]>('/api/admin/home-reports/employees', { params: { type: 1 } })).data) }
    catch (e) { setErr(await apiMessage(e)) }
  }

  /** Every report opens in a NEW tab that shows only that report (the legacy buttons had target _blank). */
  function openTab(path: string) {
    if (!openReportTab(path)) setErr('The browser blocked the report window. Allow pop-ups for this site and press the button again.')
  }

  function open(b: ReportButton) {
    setErr('')
    if (!f.from || !f.to) return setErr('Select the period (from and to).')
    for (const r of b.required ?? []) {
      if (!f[r]) return setErr(r === 'empCode' ? 'Select employee.' : `Select a ${r === 'costCenter' ? 'cost center' : r}.`)
    }
    const q = new URLSearchParams({ from: f.from, to: f.to })
    if (f.sortOrder) q.set('sortOrder', 'true')
    if (f.groupItem) q.set('groupItem', 'true')
    if (b.page) return openTab(`/admin/report-tab/workflow/${b.page}?${q}`)
    let endpoint = b.endpoint
    if (b.key === 'vemp' && f.costCenter) {
      // legacy btnVerticalEmployeeReport_Click: with a cost center chosen the page goes to SalarySheetViewer, which reads Session["reportId"], the report of the LAST salary sheet button pressed in this
      // sign-in (a stale value; without one the page failed). Same here: the last report id of this browser session.
      const last = lastReportId()
      if (!last) return setErr('Internal error occured.')
      endpoint = 'salary-sheet'
      q.set('reportId', last)
      q.set('costCenterCode', f.costCenter)
      q.set('costCenterName', costCenters.data?.find((c) => c.costcenterCode === f.costCenter)?.costcenterName ?? '')
      return openTab(`/admin/report-tab/view/${endpoint}?${q}`)
    }
    if (b.key === 'cc') {
      if (f.costCenter) {
        endpoint = 'salary-sheet'
        q.set('reportId', '3')
        rememberReportId('3')
        q.set('costCenterCode', f.costCenter)
        q.set('costCenterName', costCenters.data?.find((c) => c.costcenterCode === f.costCenter)?.costcenterName ?? '')
      } else endpoint = 'cost-center-detailed'
    } else if (b.reportId) { q.set('reportId', String(b.reportId)); rememberReportId(String(b.reportId)) }
    if (b.needs.includes('empCode')) q.set('empCode', f.empCode.trim())
    if (b.needs.includes('currency') && f.currency) q.set('currency', f.currency)
    if (b.needs.includes('empCat') && f.empCat) q.set('empCat', f.empCat)
    if (b.needs.includes('incomeYear') && f.incomeYear) q.set('incomeYear', f.incomeYear)
    if (b.needs.includes('location') && f.location) {
      q.set('locationCode', f.location)
      q.set('locationName', locations.data?.find((l) => l.branchCode === f.location)?.branchName ?? '')
    }
    if (b.needs.includes('division') && f.division) {
      q.set('divisionCode', f.division)
      q.set('divisionName', divisions.data?.find((d) => d.divisionCode === f.division)?.divisionName ?? '')
    }
    openTab(`/admin/report-tab/view/${endpoint}?${q}`)
  }

  const sel = (id: string, value: string, key: 'incomeYear' | 'costCenter' | 'location' | 'division' | 'currency' | 'empCat', options: { v: string; t: string }[], blank?: string, width = 'max-w-xs') => (
    <select id={id} className={`form-control ${width}`} value={value} onChange={(e) => setF({ ...f, [key]: e.target.value })}>
      {blank !== undefined && <option value="">{blank}</option>}
      {options.map((o) => <option key={o.v} value={o.v}>{o.t}</option>)}
    </select>
  )

  const row = 'mb-3 grid items-center gap-2 sm:grid-cols-[11rem_1fr]'
  const label = 'text-sm text-ink'

  return (
    <div>
      <PageHeader title="Salary Sheet Report" subtitle="Reports" />
      {noSalary && <div className="alert-info mb-4" role="status">No salary has been processed yet, so there is no period to report on.</div>}
      {err && <div className="alert-danger mb-4" role="alert">{err}</div>}

      <div className="card form-3d mb-5 p-4">
        {allowed(10) && (
          <div>
            <div className={row}>
              <label htmlFor="r-emp" className={label}>Select Employee:</label>
              <div className="flex flex-wrap items-center gap-2">
                <input placeholder="Employee code" id="r-emp" className="form-control max-w-xs" value={f.empCode} onChange={(e) => { setF({ ...f, empCode: e.target.value }); setWho('') }} onBlur={lookup} />
                <button type="button" className="btn-report btn-3d" onClick={openPicker}>Add Employee</button>
              </div>
            </div>
            {who && <p className="mb-3 text-sm text-muted" role="status">{who}</p>}
          </div>
        )}

        <div className="mb-3 flex flex-wrap items-center gap-x-8 gap-y-3">
          <div className="flex flex-wrap items-center gap-2">
            <label htmlFor="r-year" className={`${label} w-full shrink-0 sm:w-44`}>Income Year</label>
            {sel('r-year', f.incomeYear, 'incomeYear', (years.data ?? []).map((y) => ({ v: y, t: y })), undefined, 'w-40')}
          </div>
          <div role="group" aria-labelledby="r-period" className="flex flex-wrap items-center gap-2">
            <span id="r-period" className={label}>Period</span>
            <label htmlFor="r-from" className="sr-only">Period from</label>
            <input placeholder="YYYY-MM" id="r-from" type="month" className="form-control w-auto" value={f.from} onChange={(e) => setF({ ...f, from: e.target.value })} />
            <span aria-hidden="true" className={label}>-to-</span>
            <label htmlFor="r-to" className="sr-only">Period to</label>
            <input placeholder="YYYY-MM" id="r-to" type="month" className="form-control w-auto" value={f.to} onChange={(e) => setF({ ...f, to: e.target.value })} />
          </div>
        </div>

        <div className="mb-3 flex flex-wrap items-center gap-x-8 gap-y-3">
          <div className="flex flex-wrap items-center gap-2">
            <label htmlFor="r-cat" className={`${label} w-full shrink-0 sm:w-44`}>Employee Category</label>
            {sel('r-cat', f.empCat, 'empCat', (cats.data ?? []).map((c) => ({ v: c, t: c })), undefined, 'w-40')}
          </div>
          <div className="flex flex-wrap items-center gap-x-5 gap-y-2">
            <label className="flex items-center gap-2 text-sm text-ink"><input type="checkbox" checked={f.sortOrder} onChange={(e) => setF({ ...f, sortOrder: e.target.checked })} /> Sorted Salary Sheet</label>
            <label className="flex items-center gap-2 text-sm text-ink"><input type="checkbox" checked={f.groupItem} onChange={(e) => setF({ ...f, groupItem: e.target.checked })} /> Group Item Salary Sheet</label>
          </div>
        </div>

        <div className={row}>
          <label htmlFor="r-cc" className={label}>Cost Center</label>
          {sel('r-cc', f.costCenter, 'costCenter', (costCenters.data ?? []).map((c) => ({ v: c.costcenterCode, t: c.costcenterName })), 'Select All')}
        </div>
        <div className={row}>
          <label htmlFor="r-loc" className={label}>Location</label>
          {sel('r-loc', f.location, 'location', (locations.data ?? []).map((l) => ({ v: l.branchCode, t: l.branchName })))}
        </div>
        <div className={row}>
          <label htmlFor="r-div" className={label}>Division</label>
          {sel('r-div', f.division, 'division', (divisions.data ?? []).map((d) => ({ v: d.divisionCode, t: d.divisionName })))}
        </div>
        <div className={row}>
          <label htmlFor="r-cur" className={label}>Currency</label>
          {sel('r-cur', f.currency, 'currency', (currencies.data ?? []).map((c) => ({ v: c, t: c })))}
        </div>
      </div>

      {access.isLoading ? <SkeletonCard lines={3} /> : (
        <div className="card p-4">
          <p className="mb-4 text-sm text-muted">Choose a report{access.data && !access.data.some((a) => a.reportSelect) ? ' — your role has no report access yet.' : '.'}</p>
          {GROUPS.map((g) => (
            <section key={g.title} aria-labelledby={`grp-${g.keys[0]}`} className="mb-5">
              <h2 id={`grp-${g.keys[0]}`} className="mb-2 text-sm font-semibold text-ink">{g.title}</h2>
              <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
                {g.keys.map((k, i) => {
                  const b = BUTTONS.find((x) => x.key === k)!
                  const c = CARD[k]
                  const ok = allowed(b.event)
                  return (
                    <button key={k} type="button" className="report-card" style={{ animationDelay: `${i * 40}ms` }} disabled={!ok} onClick={() => open(b)}>
                      <span className="report-card-icon" aria-hidden="true"><i className={`bi ${c.icon}`} /></span>
                      <span className="min-w-0">
                        <span className="block text-sm font-semibold text-ink">{b.label}</span>
                        <span className="block text-xs text-muted">{ok ? c.hint : 'Not allowed for your role'}</span>
                      </span>
                      <i className="bi bi-arrow-right report-card-arrow" aria-hidden="true" />
                    </button>
                  )
                })}
              </div>
            </section>
          ))}
          <p className="mt-3 text-xs text-muted">
            Other reports: <Link to="/admin/cost-analysis" className="text-brand-ink underline">Cost Analysis</Link>.
          </p>
        </div>
      )}

      {picker && <EmployeePicker employees={picker} onClose={() => setPicker(null)} onChoose={(p) => { setF((s) => ({ ...s, empCode: p.code })); setWho(`${p.ename}, ${p.desig}, ${p.dept}`); setPicker(null) }} />}
    </div>
  )
}

const VIEWERS = ['cost-analysis', 'salary-sheet', 'cost-center-detailed', 'location-costcenter-summary', 'vertical-cost-center-summary', 'vertical-employee', 'section-50'] as const
type Viewer = (typeof VIEWERS)[number]

/** Opens one report of the selection page (the query string is passed to the API as it is). */
export function ReportViewer() {
  const { kind = '' } = useParams()
  const [params] = useSearchParams()
  const root = useRef<HTMLDivElement>(null)
  usePrintFit(root)
  const endpoint = VIEWERS.find((v) => v === kind) as Viewer | undefined
  const query = params.toString()

  const { data, isLoading, error } = useQuery({
    queryKey: ['rep-view', kind, query],
    enabled: !!endpoint, retry: false,
    queryFn: async () => (await adminApi.get<SalarySheet | HierarchyReport | VerticalReport | Section50>(`${BASE}/${kind}?${query}`)).data,
  })

  if (!endpoint) return <div><h1 className="sr-only">Report</h1><div className="alert-danger" role="alert">Unknown report.</div></div>

  let msg = ''
  if (error) {
    if (axios.isAxiosError(error) && error.response?.status === 403) msg = 'Your role is not allowed to open this report.'
    else if (axios.isAxiosError(error) && error.response?.status === 404) msg = (error.response.data as { message?: string })?.message ?? 'No data for the selected period.'
    else msg = errorMessage(error)
  }

  return (
    <div ref={root}>
      <h1 className="sr-only">{REPORT_NAMES[kind] ?? 'Report'}</h1>
      {isLoading && <SkeletonTable cols={6} rows={8} label="Loading report…" />}
      {msg && (axios.isAxiosError(error) && error.response?.status === 404 ? <NoRecord message={msg} /> : <div className="alert-danger" role="alert">{msg}</div>)}
      {data && endpoint === 'salary-sheet' && <SalarySheetTable data={data as SalarySheet} />}
      {data && endpoint === 'cost-analysis' && <SalarySheetTable data={data as SalarySheet} />}
      {data && endpoint === 'cost-center-detailed' && <HierarchyTable data={data as HierarchyReport} childLabel="Cost Center / Employee" />}
      {data && endpoint === 'location-costcenter-summary' && <HierarchyTable data={data as HierarchyReport} childLabel="Location / Cost Center" />}
      {data && endpoint === 'vertical-cost-center-summary' && <VerticalTable data={data as VerticalReport} kind="cost-center" />}
      {data && endpoint === 'vertical-employee' && <VerticalTable data={data as VerticalReport} kind="employee" />}
      {data && endpoint === 'section-50' && <Section50Table data={data as Section50} />}
    </div>
  )
}

/** "Jun-2016" -> "2016-06". */
function labelToMonth(label?: string) {
  if (!label) return ''
  const d = new Date(`1-${label.replace('-', ' ')}`)
  return Number.isNaN(d.getTime()) ? '' : `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}`
}

/**
 * LEGACY: Member/CostAnalysisReport.aspx (menu CostAnalysisReport 34): the "to" month minus the "from" month, per employee and component. The "Variance Report" button opens CostAnalysisReportViewer in a NEW tab
 * that shows only the report (the button's SetTarget() script), as every other report button of the salary sheet pages.
 */
export function CostAnalysis() {
  const [period, setPeriod] = useState({ from: '', to: '' })
  const [err, setErr] = useState('')

  const defaults = useQuery({
    queryKey: ['cost-analysis-defaults'], retry: false,
    queryFn: async () => (await adminApi.get<{ from: string; to: string }>(`${BASE}/cost-analysis/defaults`)).data,
  })
  useEffect(() => {
    if (defaults.data) setPeriod((p) => ({ from: p.from || labelToMonth(defaults.data.from), to: p.to || labelToMonth(defaults.data.to) }))
  }, [defaults.data])

  const noSalary = defaults.isError && axios.isAxiosError(defaults.error) && defaults.error.response?.status === 404

  return (
    <div>
      <PageHeader title="Cost Analysis Report" subtitle="Reports" />
      {noSalary && <div className="alert-info mb-4" role="status">No salary has been processed yet.</div>}
      {err && <div className="alert-danger mb-4" role="alert">{err}</div>}
      <form onSubmit={(e) => {
        e.preventDefault()
        if (!period.from || !period.to) return
        setErr('')
        if (!openReportTab(`/admin/report-tab/view/cost-analysis?${new URLSearchParams(period)}`)) setErr('The browser blocked the report window. Allow pop-ups for this site and press the button again.')
      }} className="card mb-5 grid gap-x-4 p-4 sm:grid-cols-3">
        <Field label="From month" htmlFor="ca-from"><input placeholder="YYYY-MM" id="ca-from" type="month" className="form-control" value={period.from} onChange={(e) => setPeriod({ ...period, from: e.target.value })} /></Field>
        <Field label="To month" htmlFor="ca-to"><input placeholder="YYYY-MM" id="ca-to" type="month" className="form-control" value={period.to} onChange={(e) => setPeriod({ ...period, to: e.target.value })} /></Field>
        <div className="flex items-end gap-2 pb-4">
          <button className="btn-report" disabled={!period.from || !period.to}>Variance Report<span className="sr-only"> (opens in a new tab)</span></button>
        </div>
      </form>
    </div>
  )
}
