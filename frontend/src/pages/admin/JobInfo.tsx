import { useEffect, useMemo, useRef, useState, type KeyboardEvent } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { FlashBar, PageHeader, useFlash } from '@/components/admin'
import { Field, SkeletonTable, BusyLabel } from '@/components/ui'

const BASE = '/api/admin/employee-job-info'
const get = async <T,>(path: string, params?: Record<string, string>) => (await adminApi.get<T>(`${BASE}/${path}`, { params })).data

interface JobEmployee {
  employeeCode: string; employeeName: string; employeeDesignation: string; dept: string; wsName: string; wsTYpe: string
  gradeCategory: string; grade: string; gradeStep: string; grossSalary: number; calculatedSalary: number
}
interface Earning { compCode: string; compName: string; cashAmount: number | string; nonCash: string; nonCashAmount: number | string; remarks: string; monthly: boolean; companyCode?: string; empCode?: string }
type Deduction = Record<string, string | number | boolean | null>

/** Deduction rows in the legacy order: [name used in the keys, amount key]. A row shows only when its optionDeduction<name> switch is on. */
const deductionRows: [string, string][] = [
  ['Tax', 'ded_tax'], ['LoanGeneral', 'ded_loan_gen'], ['LoanPF', 'ded_loan_PF'], ['Advance', 'ded_adv'], ['PF', 'ded_PF'], ['Penalty', 'ded_penalty'],
  ['Absence', 'ded_absence'], ['Lunch', 'ded_lunch'], ['Transport', 'ded_transport'], ['Insurance', 'ded_insurance'],
  ...Array.from({ length: 15 }, (_, i): [string, string] => [String(i + 1), `ded_${i + 1}`]), ['Others', 'ded_oths'],
]
const grades = Array.from({ length: 12 }, (_, i) => String(i + 1).padStart(2, '0'))
const steps = Array.from({ length: 14 }, (_, i) => String(i + 1).padStart(2, '0'))
const num = (v: unknown) => parseInt(String(v), 10) || 0
const empty = { newPosition: '', wsType: '', wsName: '', desig: '', gradeCategory: '', grade: '', gradeStep: '', actDate: '', effDate: '', remarks: '' }

const Sel = ({ id, value, options, onChange, ...aria }: { id: string; value: string; options: string[]; onChange: (v: string) => void; 'aria-invalid'?: boolean; 'aria-describedby'?: string }) => (
  <select id={id} className="form-control" value={value} onChange={(e) => onChange(e.target.value)} {...aria}>
    <option value="" />{(value && !options.includes(value) ? [...options, value] : options).map((o) => <option key={o}>{o}</option>)}
  </select>
)

/**
 * LEGACY: Member/JobInfoUI.aspx (menu 29) — pick an employee, optionally record a Transfer / Promotion (new position), copy and edit the earnings
 * and the deductions, then Update. Rules are the legacy ones: "Select employee." and "Gross salary does not match." (unadjusted must be 0).
 */
export default function JobInfo() {
  const perm = useMenuPermission(MenuId.EmployeeJobInfo)
  const { flash, ok, fail, error } = useFlash()
  const [tab, setTab] = useState<'job' | 'earnings' | 'deduction'>('job')
  const [employee, setEmployee] = useState<JobEmployee | null>(null)
  const [picking, setPicking] = useState(false)
  const [newPos, setNewPos] = useState(false)
  const [pos, setPos] = useState(empty)
  const [gross, setGross] = useState('')
  const [earnings, setEarnings] = useState<Earning[] | null>(null)
  const [deduction, setDeduction] = useState<Deduction | null>(null)

  const { data: gradeCats = [] } = useQuery({ queryKey: ['job-grade-cats'], enabled: newPos, queryFn: () => get<string[]>('grade-categories') })
  const { data: spaces = [] } = useQuery({ queryKey: ['job-spaces', pos.wsType], enabled: newPos && !!pos.wsType, queryFn: () => get<string[]>('job-spaces', { spaceType: pos.wsType }) })
  const { data: desigs = [] } = useQuery({ queryKey: ['job-desigs', pos.wsType, pos.wsName], enabled: newPos && !!pos.wsType && !!pos.wsName, queryFn: () => get<string[]>('designations', { spaceType: pos.wsType, jobSpace: pos.wsName }) })

  const reset = () => { setEmployee(null); setNewPos(false); setPos(empty); setGross(''); setEarnings(null); setDeduction(null); setTab('job') }
  const p = (patch: Partial<typeof empty>) => setPos((x) => ({ ...x, ...patch }))

  /** LEGACY showNewPositionClick: Dept / Transfer / 01 / 01, then the first job space of the level. */
  async function toggleNewPosition(on: boolean) {
    setNewPos(on)
    if (!on) return setPos(empty)
    try {
      const first = (await get<string[]>('job-spaces', { spaceType: 'Dept' }))[0] ?? ''
      setPos({ ...empty, wsType: 'Dept', newPosition: 'Transfer', grade: '01', gradeStep: '01', wsName: first })
    } catch (e) { fail(e) }
  }

  async function copyEarnings(on: boolean) {
    if (!on) return setEarnings(null)
    if (!employee) return error('Select employee.')
    try { setEarnings(await get<Earning[]>('earnings', { code: employee.employeeCode })) } catch (e) { fail(e) }
  }
  async function copyDeduction(on: boolean) {
    if (!on) return setDeduction(null)
    if (!employee) return error('Select employee.')
    try { setDeduction(await get<Deduction>('deduction', { code: employee.employeeCode })) } catch (e) { fail(e) }
  }

  const total = (earnings ?? []).reduce((s, e) => s + num(e.cashAmount), 0)
  const portion = (earnings ?? []).reduce((s, e) => s + (e.monthly ? num(e.cashAmount) : 0), 0)
  const unadjusted = num(gross) - portion

  const save = useMutation({
    mutationFn: async () => (await adminApi.post<{ saved: boolean }>(`${BASE}/job-info`, {
      addTransfer: newPos,
      transfer: newPos ? {
        empCode: employee!.employeeCode, desig: pos.desig, dept: employee!.dept, wsName: pos.wsName, grade: pos.grade, wsType: pos.wsType,
        gradeCategory: pos.gradeCategory, gradeStep: pos.gradeStep, actType: pos.newPosition, rmk: pos.remarks, actDate: pos.actDate, effDate: pos.effDate,
      } : null,
      addEarning: !!earnings, earnings,
      addDeduction: !!deduction, deduction,
    })).data,
    onSuccess: () => ok('Saved Employee Information.'), onError: fail,
  })
  const submit = () => {
    if (!employee) return error('Select employee.')
    if (earnings && unadjusted !== 0) return error('Gross salary does not match.')
    if (newPos && (!pos.actDate || !pos.effDate)) return error('Date of Decision and Effective Days are required for a new position.')
    save.mutate()
  }

  const ro = (label: string, value: string) => (
    <Field label={label} htmlFor={label}><input placeholder={label} id={label} className="form-control" readOnly value={value} /></Field>
  )
  const tabs = [['job', 'Job Info'], ['earnings', 'Earnings'], ['deduction', 'Deduction']] as const
  function tabKeys(e: KeyboardEvent<HTMLDivElement>) {
    const i = tabs.findIndex(([k]) => k === tab)
    const to = e.key === 'ArrowRight' ? (i + 1) % tabs.length : e.key === 'ArrowLeft' ? (i + tabs.length - 1) % tabs.length : e.key === 'Home' ? 0 : e.key === 'End' ? tabs.length - 1 : -1
    if (to < 0) return
    e.preventDefault()
    setTab(tabs[to][0])
    document.getElementById(`ji-tab-${tabs[to][0]}`)?.focus()
  }

  return (
    <div>
      <PageHeader title="Employee Job Info" subtitle="Employee" />
      <FlashBar flash={flash} />

      {/* WCAG 4.1.2: the tab pattern (the selected tab controls the panel, arrow keys / Home / End move between the tabs, only the selected tab is a Tab stop) */}
      <div role="tablist" aria-label="Employee job info sections" className="mb-4 flex gap-1 border-b border-line" onKeyDown={tabKeys}>
        {tabs.map(([k, label]) => (
          <button key={k} type="button" role="tab" id={`ji-tab-${k}`} aria-selected={tab === k} aria-controls={tab === k ? 'ji-panel' : undefined} tabIndex={tab === k ? 0 : -1} onClick={() => setTab(k)}
            className={`-mb-px border-b-2 px-4 py-2 text-sm font-semibold ${tab === k ? 'border-brand text-brand-ink' : 'border-transparent text-muted hover:text-ink'}`}>{label}</button>
        ))}
      </div>

      <div id="ji-panel" role="tabpanel" aria-labelledby={`ji-tab-${tab}`}>
      {tab === 'job' && (
        <div className="card p-4">
          <div className="mb-2 flex items-end gap-2">
            <div className="w-48"><Field label="Code" htmlFor="code"><input placeholder="Code" id="code" className="form-control" readOnly value={employee?.employeeCode ?? ''} /></Field></div>
            <button type="button" className="btn-brand mb-4" aria-label="Select employee" onClick={() => setPicking(true)}>....</button>
            {employee && <p className="mb-4 text-sm font-semibold text-ink">You said the information was "{employee.employeeCode}".</p>}
          </div>
          <div className="grid gap-x-4 sm:grid-cols-3">
            {ro('Employee name', employee?.employeeName ?? '')}{ro('Designation', employee?.employeeDesignation ?? '')}{ro('Location In Hier.', employee?.wsName ?? '')}
            {ro('Grade', employee ? `${employee.gradeCategory}-${employee.grade},${employee.gradeStep}` : '')}{ro('Salary', employee ? String(employee.calculatedSalary) : '')}
          </div>

          <label className="mb-3 flex items-center gap-2 text-sm font-bold text-ink"><input type="checkbox" checked={newPos} onChange={(e) => void toggleNewPosition(e.target.checked)} /> New Position</label>
          {newPos && (
            <div className="grid gap-x-4 border-t border-line pt-4 sm:grid-cols-2 lg:grid-cols-4">
              <Field label="New Position" htmlFor="np"><Sel id="np" value={pos.newPosition} options={['Transfer', 'Promotion']} onChange={(v) => p({ newPosition: v })} /></Field>
              <Field label="Placement Level" htmlFor="wt"><Sel id="wt" value={pos.wsType} options={['Company', 'Division', 'Branch', 'Dept', 'Project']} onChange={(v) => p({ wsType: v, wsName: '', desig: '' })} /></Field>
              <Field label="Job Placement" htmlFor="wn"><Sel id="wn" value={pos.wsName} options={spaces} onChange={(v) => p({ wsName: v, desig: '' })} /></Field>
              <Field label="Designation" htmlFor="ds"><Sel id="ds" value={pos.desig} options={desigs} onChange={(v) => p({ desig: v })} /></Field>
              <Field label="Grade Category" htmlFor="gc"><Sel id="gc" value={pos.gradeCategory} options={gradeCats} onChange={(v) => p({ gradeCategory: v })} /></Field>
              <Field label="Grade" htmlFor="gr"><Sel id="gr" value={pos.grade} options={grades} onChange={(v) => p({ grade: v })} /></Field>
              <Field label="Step" htmlFor="gs"><Sel id="gs" value={pos.gradeStep} options={steps} onChange={(v) => p({ gradeStep: v })} /></Field>
              <span />
              <Field label="Date of Decision" htmlFor="ad"><input placeholder="YYYY-MM-DD" id="ad" type="date" className="form-control" value={pos.actDate} onChange={(e) => p({ actDate: e.target.value })} /></Field>
              <Field label="Effective Days" htmlFor="ed"><input placeholder="YYYY-MM-DD" id="ed" type="date" className="form-control" value={pos.effDate} onChange={(e) => p({ effDate: e.target.value })} /></Field>
              <div className="sm:col-span-2 lg:col-span-4"><Field label="Remarks" htmlFor="rm"><textarea placeholder="Remarks" id="rm" rows={3} maxLength={150} className="form-control" value={pos.remarks} onChange={(e) => p({ remarks: e.target.value })} /></Field></div>
            </div>
          )}
        </div>
      )}

      {tab === 'earnings' && (
        <div className="card p-4">
          <label className="flex items-center gap-2 text-sm text-ink"><input type="checkbox" checked={!!earnings} onChange={(e) => void copyEarnings(e.target.checked)} /> Copy from existing earnings</label>
          <p className="mb-3 text-xs text-muted">If you want to edit earnings</p>
          {earnings && (
            <>
              <div className="mb-3 flex flex-wrap items-center justify-between gap-3 bg-thead p-3 text-white">
                <label className="flex items-center gap-2">Gross Salary : <input placeholder="Gross salary" className="form-control w-40 text-ink" aria-label="Gross salary" value={gross} onChange={(e) => setGross(e.target.value)} /></label>
                <span>Total Salary : <b>{total}</b></span>
              </div>
              <div className="relative overflow-x-auto">
                <table className="w-full min-w-lg border-collapse text-sm">
                  <thead><tr>{['Component', 'Amount', 'No Cash Benifit', 'No Cash Benifit(Eq. of BDT.)', 'Remarks'].map((h) => <th scope="col" key={h} className="border border-line px-2 py-1 text-left text-ink">{h || <span className="sr-only">Actions</span>}</th>)}</tr></thead>
                  <tbody>
                    {earnings.map((e, i) => (
                      <tr key={e.compCode} className="even:bg-black/[0.03]">
                        <td className="border border-line px-2 py-1 text-ink">{e.compName}</td>
                        {(['cashAmount', 'nonCash', 'nonCashAmount', 'remarks'] as const).map((f) => (
                          <td key={f} className="border border-line p-1"><input placeholder={f === 'remarks' ? 'Remarks' : f === 'nonCash' ? 'Non cash' : 'Amount'} className="form-control" aria-label={`${e.compName} ${f}`} value={String(e[f] ?? '')}
                            onChange={(ev) => setEarnings(earnings.map((x, j) => (j === i ? { ...x, [f]: ev.target.value } : x)))} /></td>
                        ))}
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <p className="mt-3 text-sm text-ink">Salary Portion: <b>{portion}</b></p>
              <p className="text-sm text-ink">Unadjusted: <b className={unadjusted === 0 ? '' : 'text-red-600 dark:text-red-400'}>{unadjusted}</b></p>
            </>
          )}
        </div>
      )}

      {tab === 'deduction' && (
        <div className="card p-4">
          <label className="flex items-center gap-2 text-sm text-ink"><input type="checkbox" checked={!!deduction} onChange={(e) => void copyDeduction(e.target.checked)} /> Copy deductions</label>
          <p className="mb-3 text-xs text-muted">If you want to edit deductions</p>
          {deduction && (
            <div className="max-w-xl">
              {deductionRows.filter(([n]) => deduction[`optionDeduction${n}`]).map(([n, key]) => (
                <div key={key} className="mb-2 grid grid-cols-2 items-center gap-3">
                  <label htmlFor={key} className="text-sm text-ink">{String(deduction[`deduction${n}`] ?? n)}</label>
                  <input id={key} className="form-control" placeholder="Amount" value={String(deduction[key] ?? '')} onChange={(e) => setDeduction({ ...deduction, [key]: e.target.value })} />
                </div>
              ))}
            </div>
          )}
        </div>
      )}
      </div>

      <div className="mt-4 flex gap-2">
        <button aria-busy={save.isPending || undefined} className="btn-brand" disabled={!perm.update && !perm.create || save.isPending} onClick={submit}><BusyLabel busy={save.isPending}>{'Update'}</BusyLabel></button>
        <button className="btn-reset" onClick={reset}><i className="bi bi-arrow-counterclockwise" aria-hidden="true" /> Reset</button>
      </div>

      {picking && <EmployeePicker onClose={() => setPicking(false)} onPick={(e) => { setEmployee(e); setGross(String(e.grossSalary)); setEarnings(null); setDeduction(null); setPicking(false) }} />}
    </div>
  )
}

/** LEGACY Select Employee dialog: search by code / name / designation / location, 10 per page. */
function EmployeePicker({ onClose, onPick }: { onClose: () => void; onPick: (e: JobEmployee) => void }) {
  const [term, setTerm] = useState('')
  const [page, setPage] = useState(0)
  const { data, isLoading, error } = useQuery({ queryKey: ['job-employees'], queryFn: () => get<JobEmployee[]>('employees') })
  const rows = useMemo(() => {
    const t = term.trim().toLowerCase()
    return (data ?? []).filter((e) => !t || [e.employeeCode, e.employeeName, e.employeeDesignation, e.wsName].some((v) => String(v).toLowerCase().includes(t)))
  }, [data, term])
  const slice = rows.slice(page * 10, page * 10 + 10)
  // WCAG 2.1.2 / 2.4.3: Escape closes the window, Tab and Shift+Tab stay inside it, the focus returns to the opener when it closes (same rules as the shared Modal; the search box keeps the first focus)
  const box = useRef<HTMLDivElement>(null)
  const closeRef = useRef(onClose)
  useEffect(() => { closeRef.current = onClose })
  useEffect(() => {
    const opener = document.activeElement as HTMLElement | null
    const key = (e: globalThis.KeyboardEvent) => {
      if (e.key === 'Escape') { closeRef.current(); return }
      if (e.key !== 'Tab' || !box.current) return
      const list = Array.from(box.current.querySelectorAll<HTMLElement>('a[href],button:not([disabled]),input:not([disabled]),select:not([disabled]),textarea:not([disabled]),[tabindex]:not([tabindex="-1"])')).filter((x) => x.getClientRects().length > 0)
      if (list.length === 0) { e.preventDefault(); return }
      const first = list[0], last = list[list.length - 1], active = document.activeElement
      if (e.shiftKey && active === first) { e.preventDefault(); last.focus() }
      else if (!e.shiftKey && active === last) { e.preventDefault(); first.focus() }
      else if (!box.current.contains(active)) { e.preventDefault(); first.focus() }
    }
    window.addEventListener('keydown', key)
    return () => { window.removeEventListener('keydown', key); opener?.focus?.() }
  }, [])

  return (
    <div ref={box} className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4" role="dialog" aria-modal="true" aria-labelledby="ji-pick-title">
      <div className="card max-h-full w-full max-w-3xl overflow-auto p-5">
        <div className="mb-3 flex items-center justify-between"><h2 id="ji-pick-title" className="text-lg font-bold text-ink">Select Employee</h2><button type="button" className="btn-report px-3 py-1" onClick={onClose} aria-label="Close">✕</button></div>
        <label htmlFor="ji-find" className="form-label">Search employees</label>
        <input id="ji-find" className="form-control mb-3" autoFocus placeholder="Search code / name / designation" value={term} onChange={(e) => { setTerm(e.target.value); setPage(0) }} />
        {error ? <div className="alert-danger" role="alert">Could not load the employees.</div> : isLoading ? <SkeletonTable /> : (
          <table className="w-full border-collapse text-sm">
            <thead><tr>{['Code', 'Name', 'Designation', 'Location', ''].map((h) => <th scope="col" key={h} className="border border-line px-2 py-1 text-left text-ink">{h || <span className="sr-only">Actions</span>}</th>)}</tr></thead>
            <tbody className="[&_td]:border [&_td]:border-line [&_td]:px-2 [&_td]:py-1 [&_td]:text-ink">
              {slice.map((e) => (
                <tr key={e.employeeCode} className="even:bg-black/[0.03]"><td>{e.employeeCode}</td><td>{e.employeeName}</td><td>{e.employeeDesignation}</td><td>{e.wsName}</td><td><button type="button" className="btn-brand px-3 py-1" aria-label={`Select ${e.employeeName || e.employeeCode}`} onClick={() => onPick(e)}>Select</button></td></tr>
              ))}
              {slice.length === 0 && <tr><td colSpan={5} className="text-center text-muted">No data available</td></tr>}
            </tbody>
          </table>
        )}
        <div className="mt-3 flex items-center justify-between text-sm text-muted">
          <span>{rows.length ? `Showing ${page * 10 + 1} to ${Math.min(rows.length, page * 10 + 10)} of ${rows.length}` : ''}</span>
          <span className="flex gap-2"><button className="btn-report px-3 py-1" disabled={page === 0} onClick={() => setPage(page - 1)}>Previous</button><button className="btn-report px-3 py-1" disabled={(page + 1) * 10 >= rows.length} onClick={() => setPage(page + 1)}>Next</button></span>
        </div>
      </div>
    </div>
  )
}
