import type { ReactNode } from 'react'

/** Shapes of the report endpoints (api/admin/reports/*), camelCase as the API writes them. */
export interface SheetRow {
  month?: number
  sl?: number
  code?: string
  name?: string
  designation?: string
  salary: number[]
  salarySubTotal: number
  deductions: number[]
  deductionSubTotal: number
  netPayable: number
}
export interface SheetTotal { salary: number[]; salarySubTotal: number; deductions: number[]; deductionSubTotal: number; netPayable: number }
interface SheetBase {
  companyName: string
  reportId: number
  reportHeader: string
  headerLines: string[]
  periodFrom: string
  periodTo: string
  noRecord: boolean
  noRecordMessage: string | null
  salaryColumns: string[]
  deductionColumns: string[]
  total: SheetTotal | null
}
export interface SalarySheet extends SheetBase { rows: SheetRow[] }
export interface HierarchyNode {
  code: string | null
  name: string
  salary: number[]
  salarySubTotal: number
  deductions: number[]
  deductionSubTotal: number
  netPayable: number
  children: HierarchyNode[] | null
}
export interface HierarchyReport extends SheetBase { groups: HierarchyNode[] }
export interface VerticalReport { companyName: string; monthOrPeriod: string; period: string; rows: Record<string, string | number | null>[] }
export interface Section50 {
  companyName: string
  reportHeader: string
  monthLabel: string
  noRecord: boolean
  noRecordMessage: string | null
  columns: string[]
  rows: {
    code: string; name: string; designation: string; tin: string; amounts: number[]; total: number; taxDeducted: number
    challanNo: string; challanDate: string; bankName: string; challanAmount: number; cumulativeDeduction: number; remarks: string
  }[]
}

export const money = (n: number | null | undefined) => (n ?? 0).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })

/** 201606 -> "Jun-2016" (report 1 is one row per salary month). */
export function monthLabel(abs: number) {
  const y = Math.floor(abs / 100), m = abs % 100
  return new Date(y, m - 1, 1).toLocaleString('en-US', { month: 'short', year: 'numeric' }).replace(' ', '-')
}

const th = 'border border-white/40 bg-thead px-2.5 py-1.5 text-center font-semibold text-white whitespace-nowrap'
const td = 'border border-line px-2.5 py-1.5 text-ink whitespace-nowrap'
const num = `${td} text-right tabular-nums`

/** The title block every report printed: company, report header lines, period. */
export function ReportTitle({ company, lines, sub }: { company: string; lines: string[]; sub?: string }) {
  return (
    <div className="mb-4 text-center">
      <h2 className="text-lg font-semibold text-ink">{company}</h2>
      {lines.map((l, i) => <p key={i} className="text-sm text-ink">{l}</p>)}
      {sub && <p className="text-sm text-muted">{sub}</p>}
    </div>
  )
}

export function NoRecord({ message }: { message?: string | null }) {
  return <div className="alert-info" role="status">{message ?? 'No record found for the selected period.'}</div>
}

/** The scrolling frame of a report table. `label` (the report's title lines) names the region and is the table's caption (WCAG 1.3.1 / 2.4.6), so two reports are not both "Report table". */
function Frame({ label, children }: { label: string; children: ReactNode }) {
  return <div className="card relative overflow-x-auto" tabIndex={0} role="region" aria-label={`${label} (scrollable)`}><table className="w-full min-w-max border-collapse text-sm"><caption className="sr-only">{label}</caption>{children}</table></div>
}
const titleOf = (lines: (string | null | undefined)[], fallback: string) => lines.filter(Boolean).join(', ') || fallback

/** SalarySheetViewer (reports 1, 2, 3, 4 ... 11) and the cost-analysis variance report: one row per employee (or per month for report 1). */
export function SalarySheetTable({ data }: { data: SalarySheet }) {
  // Report 1 (one employee) has a row per month; the cost-analysis result also says reportId 1 but has employee rows.
  const one = data.rows.length > 0 && data.rows[0].month !== undefined
  const lead = one ? 1 : data.reportId === 4 ? 3 : 4
  return (
    <>
      <ReportTitle company={data.companyName} lines={data.headerLines} sub={`Period:${data.periodFrom}   To:${data.periodTo}`} />
      {data.noRecord ? <NoRecord message={data.noRecordMessage} /> : (
        <Frame label={titleOf(data.headerLines, 'Report table')}>
          <thead>
            <tr>
              {one ? <th scope="col" className={th}>Month</th> : <><th scope="col" className={th}>SL</th><th scope="col" className={th}>Code</th><th scope="col" className={th}>Employee Name</th>{data.reportId !== 4 && <th scope="col" className={th}>Designation</th>}</>}
              {data.salaryColumns.map((c) => <th scope="col" key={`s${c}`} className={th}>{c}</th>)}
              <th scope="col" className={th}><span className="sr-only">Salary </span>Sub-Total</th>
              {data.deductionColumns.map((c) => <th scope="col" key={`d${c}`} className={th}>{c}</th>)}
              <th scope="col" className={th}><span className="sr-only">Deduction </span>Sub-Total</th>
              <th scope="col" className={th}>Net Payable</th>
            </tr>
          </thead>
          <tbody>
            {data.rows.map((r, i) => (
              <tr key={i} className="even:bg-black/[0.03]">
                {one ? <td className={td}>{monthLabel(r.month ?? 0)}</td> : <><td className={`${td} text-center`}>{r.sl ?? i + 1}</td><td className={td}>{r.code}</td><td className={td}>{r.name}</td>{data.reportId !== 4 && <td className={td}>{r.designation}</td>}</>}
                {r.salary.map((v, j) => <td key={j} className={num}>{money(v)}</td>)}
                <td className={`${num} font-semibold`}>{money(r.salarySubTotal)}</td>
                {r.deductions.map((v, j) => <td key={j} className={num}>{money(v)}</td>)}
                <td className={`${num} font-semibold`}>{money(r.deductionSubTotal)}</td>
                <td className={`${num} font-semibold`}>{money(r.netPayable)}</td>
              </tr>
            ))}
            {data.total && (
              <tr className="bg-brand-soft font-semibold">
                <td className={`${td} text-right`} colSpan={lead}>Total</td>
                {data.total.salary.map((v, j) => <td key={j} className={num}>{money(v)}</td>)}
                <td className={num}>{money(data.total.salarySubTotal)}</td>
                {data.total.deductions.map((v, j) => <td key={j} className={num}>{money(v)}</td>)}
                <td className={num}>{money(data.total.deductionSubTotal)}</td>
                <td className={num}>{money(data.total.netPayable)}</td>
              </tr>
            )}
          </tbody>
        </Frame>
      )}
    </>
  )
}

/** CostcenterReportViewer (all cost centres, each with its employees) and LoactionCostcenterSummaryViewer (each location with its cost centres). */
export function HierarchyTable({ data, childLabel }: { data: HierarchyReport; childLabel: string }) {
  const rows = (n: HierarchyNode, depth: number, key: string): ReactNode => (
    <>
      <tr key={key} className={depth === 0 ? 'bg-brand-soft font-semibold' : 'even:bg-black/[0.03]'}>
        <td className={td} style={{ paddingLeft: `${0.625 + depth * 1.25}rem` }}>{n.code ? `${n.code} – ` : ''}{n.name}</td>
        {n.salary.map((v, j) => <td key={j} className={num}>{money(v)}</td>)}
        <td className={`${num} font-semibold`}>{money(n.salarySubTotal)}</td>
        {n.deductions.map((v, j) => <td key={j} className={num}>{money(v)}</td>)}
        <td className={`${num} font-semibold`}>{money(n.deductionSubTotal)}</td>
        <td className={`${num} font-semibold`}>{money(n.netPayable)}</td>
      </tr>
      {n.children?.map((c, i) => rows(c, depth + 1, `${key}-${i}`))}
    </>
  )
  return (
    <>
      <ReportTitle company={data.companyName} lines={data.headerLines} sub={`${data.periodFrom} – ${data.periodTo}`} />
      {data.noRecord ? <NoRecord message={data.noRecordMessage} /> : (
        <Frame label={titleOf(data.headerLines, 'Report table')}>
          <thead>
            <tr>
              <th scope="col" className={th}>Name ({childLabel})</th>
              {data.salaryColumns.map((c) => <th scope="col" key={`s${c}`} className={th}>{c}</th>)}
              <th scope="col" className={th}>Salary Sub Total</th>
              {data.deductionColumns.map((c) => <th scope="col" key={`d${c}`} className={th}>{c}</th>)}
              <th scope="col" className={th}>Deduction Sub Total</th>
              <th scope="col" className={th}>Net Payable</th>
            </tr>
          </thead>
          <tbody>
            {data.groups.map((g, i) => rows(g, 0, String(i)))}
            {data.total && (
              <tr className="bg-brand-soft font-semibold">
                <td className={`${td} text-right`}>Total</td>
                {data.total.salary.map((v, j) => <td key={j} className={num}>{money(v)}</td>)}
                <td className={num}>{money(data.total.salarySubTotal)}</td>
                {data.total.deductions.map((v, j) => <td key={j} className={num}>{money(v)}</td>)}
                <td className={num}>{money(data.total.deductionSubTotal)}</td>
                <td className={num}>{money(data.total.netPayable)}</td>
              </tr>
            )}
          </tbody>
        </Frame>
      )}
    </>
  )
}

/** VerticalCostCenterSummary / VerticalEmployeeSalarySheet: one row per item. */
export function VerticalTable({ data, kind }: { data: VerticalReport; kind: 'cost-center' | 'employee' }) {
  const cols: { key: string; label: string; right?: boolean; money?: boolean }[] = kind === 'cost-center'
    ? [{ key: 'costCenterCode', label: 'Cost Center Code' }, { key: 'costCenter', label: 'Cost Center' }, { key: 'item', label: 'Item' }, { key: 'subCodeText', label: 'Account' },
       { key: 'amount', label: 'Amount', right: true, money: true }, { key: 'type', label: 'Type' }]
    : [{ key: 'employeeCode', label: 'Code' }, { key: 'employeeName', label: 'Name' }, { key: 'designation', label: 'Designation' }, { key: 'category', label: 'Category' },
       { key: 'item', label: 'Item' }, { key: 'amount', label: 'Amount', right: true, money: true }]
  return (
    <>
      <ReportTitle company={data.companyName} lines={[kind === 'cost-center' ? 'Vertical Cost Center Summary' : 'Vertical Employee Salary Sheet', data.monthOrPeriod]} sub={data.period} />
      <Frame label={titleOf([kind === 'cost-center' ? 'Vertical Cost Center Summary' : 'Vertical Employee Salary Sheet', data.monthOrPeriod], 'Report table')}>
        <thead><tr>{cols.map((c) => <th scope="col" key={c.key} className={th}>{c.label}</th>)}</tr></thead>
        <tbody>
          {data.rows.map((r, i) => (
            <tr key={i} className="even:bg-black/[0.03]">
              {cols.map((c) => <td key={c.key} className={c.right ? num : td}>{c.money ? money(Number(r[c.key])) : String(r[c.key] ?? '').trim()}</td>)}
            </tr>
          ))}
        </tbody>
      </Frame>
    </>
  )
}

/** The 23-column Section 50 table. */
export function Section50Table({ data }: { data: Section50 }) {
  return (
    <>
      <ReportTitle company={data.companyName} lines={[data.reportHeader]} sub={`For the month of: ${data.monthLabel}`} />
      {data.noRecord ? <NoRecord message={data.noRecordMessage} /> : (
        <Frame label={titleOf([data.reportHeader], 'Report table')}>
          <thead><tr>{data.columns.map((c, i) => <th scope="col" key={i} className={`${th} whitespace-normal`}>{c}</th>)}</tr></thead>
          <tbody>
            {data.rows.map((r, i) => (
              <tr key={i} className="even:bg-black/[0.03]">
                <td className={td}>{r.code}</td><td className={td}>{r.name}</td><td className={td}>{r.designation}</td><td className={td}>{r.tin}</td>
                {r.amounts.map((v, j) => <td key={j} className={num}>{money(v)}</td>)}
                <td className={`${num} font-semibold`}>{money(r.total)}</td>
                <td className={num}>{money(r.taxDeducted)}</td>
                <td className={td}>{r.challanNo}</td><td className={td}>{r.challanDate}</td><td className={td}>{r.bankName}</td>
                <td className={num}>{money(r.challanAmount)}</td>
                <td className={num}>{money(r.cumulativeDeduction)}</td>
                <td className={td}>{r.remarks}</td>
              </tr>
            ))}
          </tbody>
        </Frame>
      )}
    </>
  )
}
