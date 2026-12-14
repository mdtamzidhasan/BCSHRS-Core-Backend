import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import axios from 'axios'
import { memberApi, errorMessage } from '@/lib/api'
import { SkeletonCard } from '@/components/ui'
import { Modal, PdfFrame, apiMessage, printPdf } from '@/components/report'
import { PdfListWindow } from '@/components/pdfList'

const API = '/api/member/reports'

interface MonthOption { value: number; text: string }
interface Access {
  payslip: boolean; employeeDetails: boolean; investmentLetter: boolean; taxComputationMonthly: boolean; taxComputationYearly: boolean
  pfCertificate: boolean; salaryCertificate: boolean; costToTheCompany: boolean; otherReports: boolean
}
interface Home { incomeYears: string[]; months: MonthOption[]; defaultMonth: number; pfYears: string[]; access: Access; notification: string | null }

/**
 * LEGACY: Member/REmployeeUI.aspx + Scripts/employee.js — Income Year / Month / PF Year selects and the report buttons in the legacy order and wording. A button is shown when the company switch of its
 * report is on (GetMemberReportAccess); the text after the fixed words follows the selected month / income year, as the legacy labels did. The PF Year select belongs to the PF report only.
 * `pdf` is the file of the report under api/member/reports: the report opens in a window as the PDF itself (the same file that is saved and printed).
 */
const REPORTS: { key: string; name: string; flag: keyof Access; fixed: string; tail?: (month: string, year: string) => string; pdf: string }[] = [
  { key: 'payslip', name: 'Employee Payslip', flag: 'payslip', fixed: 'Payslip with bank transfer details', tail: (m) => ` for the month of ${m}`, pdf: 'payslip.pdf' },
  { key: 'employee-details', name: 'Employee Details', flag: 'employeeDetails', fixed: 'Employee details', pdf: 'employee-details.pdf' },
  { key: 'investment-letter', name: 'Investment Letter', flag: 'investmentLetter', fixed: 'Investment Notification Letter for the', tail: (_m, y) => ` income year in ${y}`, pdf: 'investment-letter.pdf' },
  { key: 'tax-computation/yearly', name: 'Yearly Tax Computation', flag: 'taxComputationYearly', fixed: 'Tax Computation for the ', tail: (_m, y) => ` income year in ${y}`, pdf: 'tax-computation/yearly.pdf' },
  { key: 'tax-computation/monthly', name: 'Monthly Tax Computation', flag: 'taxComputationMonthly', fixed: 'Tax Computation for the ', tail: (m) => ` Month of ${m}`, pdf: 'tax-computation/monthly.pdf' },
  { key: 'salary-certificate', name: 'Salary Certificate', flag: 'salaryCertificate', fixed: 'Salary Certificate for the', tail: (_m, y) => ` income year in ${y}`, pdf: 'salary-certificate.pdf' },
  { key: 'pdfs', name: 'Others Reports', flag: 'otherReports', fixed: 'Others  Reports', pdf: 'pdfs' },
  { key: 'pf-certificate', name: 'PF Report', flag: 'pfCertificate', fixed: 'PF  Reports', pdf: 'pf-certificate.pdf' },
  { key: 'cost-to-the-company', name: 'Cost to the Company', flag: 'costToTheCompany', fixed: 'Reimbursement of Expense Claims Payment:', tail: (m) => ` for the month of ${m}`, pdf: 'cost-to-the-company.pdf' },
]

type View = { name: string; file: string; state: 'loading' } | { name: string; file: string; state: 'message'; message: string } | { name: string; file: string; state: 'pdf'; blob: Blob; url: string }

export default function MemberDashboard() {
  const home = useQuery({ queryKey: ['member-home'], queryFn: async () => (await memberApi.get<Home>(`${API}/home`)).data })
  const h = home.data

  const [incomeYear, setIncomeYear] = useState('')
  const [month, setMonth] = useState('')
  const [pfYear, setPfYear] = useState('')
  const [view, setView] = useState<View | null>(null)
  const [notify, setNotify] = useState(false)
  const [others, setOthers] = useState(false)
  const frame = useRef<HTMLIFrameElement>(null)

  // the lists start on their first item, the month list on the month the API names (the legacy: the latest approved month)
  useEffect(() => {
    if (!h) return
    setIncomeYear((v) => v || h.incomeYears[0] || '')
    setMonth((v) => v || String(h.defaultMonth))
    setPfYear((v) => v || h.pfYears[0] || '')
    if (h.notification) setNotify(true)
  }, [h])

  const monthText = h?.months.find((m) => String(m.value) === month)?.text ?? ''

  async function open(r: (typeof REPORTS)[number]) {
    if (r.key === 'pdfs') { setOthers(true); return }                    // "Others  Reports": the list of the files HR published, not one PDF report
    setView({ name: r.name, file: r.key, state: 'loading' })
    try {
      const res = await memberApi.get<Blob>(`${API}/${r.pdf}`, { params: { incomeYear, month, pfYear }, responseType: 'blob' })
      setView({ name: r.name, file: r.key, state: 'pdf', blob: res.data, url: URL.createObjectURL(res.data) })
    } catch (e) {
      const status = axios.isAxiosError(e) ? e.response?.status : undefined
      setView({ name: r.name, file: r.key, state: 'message', message: status === 404 || status === 405 ? 'This report is not available yet — its endpoint is not in the ASP.NET API.' : await apiMessage(e) })
    }
  }

  // the PDF address is released when the window closes or another report replaces it
  const url = view?.state === 'pdf' ? view.url : null
  useEffect(() => () => { if (url) URL.revokeObjectURL(url) }, [url])

  function save() {
    if (view?.state !== 'pdf') return
    const a = document.createElement('a')
    a.href = view.url
    a.download = `${view.file.replace('/', '-')}.pdf`
    a.click()
  }

  const row = 'grid items-center gap-2 sm:grid-cols-[8rem_1fr]'
  const visible = h ? REPORTS.filter((r) => h.access[r.flag]) : []

  return (
    <div>
      <p className="mb-1 text-xs uppercase tracking-wide text-muted">workspace</p>
      <h1 className="mb-4 text-2xl font-semibold text-ink">Home</h1>

      {home.error && <div className="alert-danger mb-3" role="alert">{errorMessage(home.error)}</div>}
      {home.isLoading && <SkeletonCard />}

      {h && (
        <>
          <div className="mb-4 grid max-w-3xl gap-3 sm:grid-cols-2">
            <div className={row}>
              <label htmlFor="income_year" className="text-sm text-ink">Income Year:</label>
              <select id="income_year" className="form-control" value={incomeYear} onChange={(e) => setIncomeYear(e.target.value)}>{h.incomeYears.map((y) => <option key={y}>{y}</option>)}</select>
            </div>
            <div className={row}>
              <label htmlFor="month" className="text-sm text-ink">Month:</label>
              <select id="month" className="form-control" value={month} onChange={(e) => setMonth(e.target.value)}>{h.months.map((m) => <option key={m.value} value={m.value}>{m.text}</option>)}</select>
            </div>
            {h.access.pfCertificate && (
              <div className={row}>
                <label htmlFor="pf_year" className="text-sm text-ink">PF Year:</label>
                <select id="pf_year" className="form-control" value={pfYear} onChange={(e) => setPfYear(e.target.value)}>{h.pfYears.map((y) => <option key={y}>{y}</option>)}</select>
              </div>
            )}
          </div>

          {/* w-fit: the column is as wide as the longest button; every button fills it, so all have that one width */}
          <div className="flex w-fit max-w-full flex-col gap-2">
            {visible.map((r) => (
              <button key={r.key} type="button" className="btn-report w-full px-8 py-1.5" onClick={() => open(r)}>{r.fixed}{r.tail?.(monthText, incomeYear)}</button>
            ))}
            {visible.length === 0 && <p className="text-sm text-muted">No report is available for you here.</p>}
          </div>
        </>
      )}

      {notify && h?.notification && (
        <Modal title="Notification" onClose={() => setNotify(false)}>
          <div className="p-5"><p className="text-ink">{h.notification}</p></div>
          <div className="flex justify-end gap-2 border-t border-line p-3">
            <Link to="/member/add-mobile" className="btn-report" onClick={() => setNotify(false)}>Ok</Link>
            <button type="button" className="btn-report" onClick={() => setNotify(false)}>Not Now</button>
          </div>
        </Modal>
      )}

      {others && <PdfListWindow api={memberApi} listUrl={`${API}/pdfs`} fileUrl={(id) => `${API}/pdfs/${id}/file`} title="Others Reports" onClose={() => setOthers(false)} />}

      {view && (
        <Modal title={view.name} wide onClose={() => setView(null)}>
          <div className="flex flex-wrap gap-2 border-b border-line p-3">
            <button type="button" className="btn-report" onClick={() => setView(null)}>Close</button>
            {view.state === 'pdf' && <button type="button" className="btn-report" onClick={save}>Save as PDF</button>}
            {view.state === 'pdf' && <button type="button" className="btn-report" onClick={() => printPdf(view.blob)}>Print</button>}
          </div>
          <div className="min-h-0 flex-1 overflow-auto p-3" role="region" aria-label="Report" tabIndex={0}>
            {view.state === 'loading' && <SkeletonCard lines={8} label="Loading report…" />}
            {view.state === 'message' && <div className="alert-info" role="status">{view.message}</div>}
            {view.state === 'pdf' && <PdfFrame frameRef={frame} url={view.url} title={`${view.name} (PDF)`} />}
          </div>
          {/* the end of the window: Tab leaves the PDF frame onto this button, so the focus never falls out of the window */}
          <div className="flex justify-end border-t border-line p-3"><button type="button" className="btn-report" onClick={() => setView(null)}>Close</button></div>
        </Modal>
      )}
    </div>
  )
}
