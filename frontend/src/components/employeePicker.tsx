import { useState } from 'react'
import { Modal } from '@/components/report'

/** An employee of the "Add Employee" list (Employer.aspx GetEmployeeList: code, name, designation, department). */
export interface Emp { code: string; ename: string; desig: string; dept: string }

/** The page buttons of the legacy DataTables list: all pages up to 7, otherwise the first, the last, the neighbours and "…". */
function pageButtons(current: number, count: number): (number | '…')[] {
  if (count <= 7) return Array.from({ length: count }, (_, i) => i + 1)
  if (current <= 4) return [1, 2, 3, 4, 5, '…', count]
  if (current >= count - 3) return [1, '…', count - 4, count - 3, count - 2, count - 1, count]
  return [1, '…', current - 1, current, current + 1, '…', count]
}

/** The employee list of "Add Employee" — the legacy DataTables list: "Show N entries" (left), Search (right), a click on any part of a row chooses the employee, page buttons and the count line. */
export function EmployeePicker({ employees, onChoose, onClose }: { employees: Emp[]; onChoose: (p: Emp) => void; onClose: () => void }) {
  const [find, setFind] = useState('')
  const [size, setSize] = useState(10)
  const [page, setPage] = useState(1)
  const rows = employees.filter((p) => `${p.code} ${p.ename} ${p.desig} ${p.dept}`.toLowerCase().includes(find.toLowerCase()))
  const pageCount = Math.max(1, Math.ceil(rows.length / size))
  const current = Math.min(page, pageCount)
  const start = (current - 1) * size
  const shown = rows.slice(start, start + size)
  const choose = onChoose
  return (
    <Modal title="Select an employee" onClose={onClose}>
      <div className="flex flex-wrap items-center justify-between gap-3 p-3">
        <div className="flex items-center gap-2 text-sm text-ink">
          <label htmlFor="hr-size">Show</label>
          <select id="hr-size" className="form-control w-auto" value={size} onChange={(e) => { setSize(Number(e.target.value)); setPage(1) }}>
            {[10, 25, 50, 100].map((n) => <option key={n} value={n}>{n}</option>)}
          </select>
          <span>entries</span>
        </div>
        <div className="flex items-center gap-2 text-sm text-ink">
          <label htmlFor="hr-find">Search:</label>
          <input placeholder="Search employee" id="hr-find" className="form-control w-56" value={find} onChange={(e) => { setFind(e.target.value); setPage(1) }} />
        </div>
      </div>
      <div className="min-h-0 flex-1 overflow-auto px-3">
        <table className="w-full border-collapse text-sm">
          <caption className="sr-only">Employees. Select a row to choose the employee.</caption>
          <thead className="sticky top-0"><tr>{['Code', 'Name', 'Desig', 'Dept'].map((h) => <th key={h} scope="col" className="border border-white/40 bg-thead px-3 py-2 text-left font-semibold text-white">{h}</th>)}</tr></thead>
          <tbody>
            {shown.map((p) => (
              <tr key={p.code} className="cursor-pointer even:bg-black/[0.03] hover:bg-black/[0.07]" onClick={() => choose(p)}>
                <th scope="row" className="border border-line px-3 py-1.5 text-left font-normal">
                  <button type="button" className="w-full text-left font-medium text-ink underline" onClick={(e) => { e.stopPropagation(); choose(p) }}>{p.code}</button>
                </th>
                <td className="border border-line px-3 py-1.5 text-ink">{p.ename}</td>
                <td className="border border-line px-3 py-1.5 text-ink">{p.desig}</td>
                <td className="border border-line px-3 py-1.5 text-ink">{p.dept}</td>
              </tr>
            ))}
            {shown.length === 0 && <tr><td colSpan={4} className="border border-line px-3 py-3 text-center text-muted">No matching records found</td></tr>}
          </tbody>
        </table>
      </div>
      <div className="flex flex-wrap items-center justify-between gap-3 p-3 text-sm text-ink">
        <p role="status">
          Showing {rows.length === 0 ? 0 : start + 1} to {Math.min(start + size, rows.length)} of {rows.length} entries
          {rows.length !== employees.length && ` (filtered from ${employees.length} total entries)`}
        </p>
        <nav aria-label="Employee list pages" className="flex flex-wrap items-center gap-1">
          <button type="button" className="btn-report px-3 py-1" disabled={current <= 1} onClick={() => setPage(current - 1)}>Previous</button>
          {pageButtons(current, pageCount).map((n, i) => n === '…'
            ? <span key={`gap${i}`} aria-hidden="true" className="px-2">…</span>
            : <button key={n} type="button" className={n === current ? 'btn-report px-3 py-1' : 'btn-outline px-3 py-1'} aria-current={n === current ? 'page' : undefined} aria-label={`Page ${n}`} onClick={() => setPage(n)}>{n}</button>)}
          <button type="button" className="btn-report px-3 py-1" disabled={current >= pageCount} onClick={() => setPage(current + 1)}>Next</button>
        </nav>
      </div>
      <div className="flex justify-end border-t border-line p-3"><button type="button" className="btn-report" onClick={onClose}>Close</button></div>
    </Modal>
  )
}
