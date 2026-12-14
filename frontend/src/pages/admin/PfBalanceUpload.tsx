import { useRef, useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { DataTable, FlashBar, PageHeader, useFlash } from '@/components/admin'
import { BusyLabel } from '@/components/ui'

interface Lists { items: string[]; pfYears: string[]; months?: { value: number; text: string }[] }
interface Row { code: string; name: string; designation: string; amount: number; valid: 'YES' | 'NO' }

/**
 * LEGACY: PFReport/UploadPFBalanceUI.aspx (menus "Upload PF Data" 50 and "PF Balance Upload" 52 open this one page): choose an Excel file, the Item Name (the PF balance column) and the PFYear, name the
 * worksheet and the columns of the employee code and of the value (1 = column A), "ReadStart" shows the rows with "Valid?" (YES = the employee exists), "Save" writes the value of the YES rows.
 * The two debug columns of the legacy grid ("CompanyCode6" / "CompanyCode7") are not shown.
 */
/** The two pages of the legacy that differ only in the endpoint, the menus and the Month drop-down (Profit Upload). */
export interface PfUploadKind { title: string; path: string; queryKey: string; menus: [number, number?]; withMonth: boolean }

export function PfUploadPage({ kind }: { kind: PfUploadKind }) {
  const first = useMenuPermission(kind.menus[0])
  const second = useMenuPermission(kind.menus[1] ?? -1)
  const canSave = first.create || first.update || second.create || second.update
  const { flash, ok, fail, error } = useFlash()
  const file = useRef<HTMLInputElement>(null)
  const [item, setItem] = useState('')
  const [pfYear, setPfYear] = useState('')
  const [month, setMonth] = useState('')
  const [sheet, setSheet] = useState('')
  const [empCol, setEmpCol] = useState('')
  const [valueCol, setValueCol] = useState('')
  const [rows, setRows] = useState<Row[]>([])
  const [problems, setProblems] = useState<string[]>([])

  const { data: lists } = useQuery({ queryKey: [kind.queryKey], queryFn: async () => (await adminApi.get<Lists>(kind.path)).data })
  const chosenItem = item || lists?.items[0] || ''
  const chosenYear = pfYear || lists?.pfYears[0] || ''
  const chosenMonth = month || String(lists?.months?.[0]?.value ?? '')

  const read = useMutation({
    mutationFn: async () => {
      const f = file.current?.files?.[0]
      const form = new FormData()
      if (f) form.append('file', f)
      form.append('worksheet', sheet)
      form.append('empCol', empCol)
      form.append('valueCol', valueCol)
      return (await adminApi.post<{ rows: Row[] }>(`${kind.path}/read`, form)).data
    },
    onSuccess: (d) => { setRows(d.rows); setProblems([]) },
    onError: (e) => { setRows([]); fail(e) },
  })
  const save = useMutation({
    mutationFn: async () => (await adminApi.post<{ message: string; saved: number; errors: string[] }>(`${kind.path}/save`, { item: chosenItem, pfYear: chosenYear, ...(kind.withMonth ? { month: Number(chosenMonth) } : {}), rows: rows.map((r) => ({ code: r.code, amount: r.amount })) })).data,
    onSuccess: (d) => { setProblems(d.errors); ok(d.message) },
    onError: fail,
  })

  const readStart = () => { if (!file.current?.files?.[0]) return error('Select a excel file to read.'); read.mutate() }
  const submit = () => (rows.length === 0 ? error('Read a file first.') : save.mutate())

  return (
    <div>
      <PageHeader title={kind.title} subtitle="Others" />
      <FlashBar flash={flash} />
      {/* WCAG 4.1.3: the result of ReadStart is announced (the rows appear further down without a message) */}
      <p role="status" className="sr-only">{read.isSuccess ? `${rows.length} row(s) read from the file.` : ''}</p>
      {problems.length > 0 && (
        <div className="alert-danger mb-4" role="alert">
          <p className="font-semibold">These rows could not be saved:</p>
          <ul className="list-disc pl-5">{problems.map((p, i) => <li key={i}>{p}</li>)}</ul>
        </div>
      )}
      <form noValidate onSubmit={(e) => { e.preventDefault(); readStart() }} className="card max-w-4xl space-y-4 p-4">
        <div>
          <label htmlFor="pfu-file" className="form-label">Xls file path:</label>
          <input id="pfu-file" ref={file} type="file" accept=".xls,.xlsx" className="form-control" />
        </div>
        <div className="grid gap-4 sm:grid-cols-2">
          <div>
            <label htmlFor="pfu-item" className="form-label">Item Name:</label>
            <select id="pfu-item" className="form-control" value={chosenItem} onChange={(e) => setItem(e.target.value)}>
              {lists?.items.map((i) => <option key={i} value={i}>{i}</option>)}
            </select>
          </div>
          <div>
            <label htmlFor="pfu-year" className="form-label">PFYear</label>
            <select id="pfu-year" className="form-control" value={chosenYear} onChange={(e) => setPfYear(e.target.value)}>
              {lists?.pfYears.map((y) => <option key={y} value={y}>{y}</option>)}
            </select>
          </div>
        </div>
        {kind.withMonth && (
          <div className="sm:max-w-xs">
            <label htmlFor="pfu-month" className="form-label">Select Month</label>
            <select id="pfu-month" className="form-control" value={chosenMonth} onChange={(e) => setMonth(e.target.value)}>
              {lists?.months?.map((m) => <option key={m.value} value={m.value}>{m.text}</option>)}
            </select>
          </div>
        )}
        <div className="grid gap-4 sm:grid-cols-3">
          <div>
            <label htmlFor="pfu-sheet" className="form-label">Worksheet Name:</label>
            <input placeholder="Sheet name" id="pfu-sheet" className="form-control" value={sheet} onChange={(e) => setSheet(e.target.value)} autoComplete="off" />
          </div>
          <div>
            <label htmlFor="pfu-emp" className="form-label">Employee Code Col.</label>
            <input placeholder="Employee column" id="pfu-emp" className="form-control" inputMode="numeric" value={empCol} onChange={(e) => setEmpCol(e.target.value)} autoComplete="off" />
          </div>
          <div>
            <label htmlFor="pfu-value" className="form-label">Value Col.</label>
            <input placeholder="Value column" id="pfu-value" className="form-control" inputMode="numeric" value={valueCol} onChange={(e) => setValueCol(e.target.value)} autoComplete="off" />
          </div>
        </div>
        <div className="text-center"><button aria-busy={read.isPending || undefined} type="submit" className="btn-report" disabled={read.isPending}><BusyLabel busy={read.isPending}>{'ReadStart'}</BusyLabel></button></div>
      </form>

      {rows.length > 0 && (
        <div className="mt-5">
          <DataTable caption="Rows read from the file" head={['Emp. Code', 'Emp. Name', 'Emp. Designation', 'Amount', 'Valid?']}>
            {rows.map((r, i) => (
              <tr key={i}>
                <td>{r.code}</td>
                <td>{r.name}</td>
                <td>{r.designation}</td>
                <td>{r.amount}</td>
                <td>{r.valid}</td>
              </tr>
            ))}
          </DataTable>
        </div>
      )}
      {canSave && <div className="mt-4 text-center"><button aria-busy={save.isPending || undefined} type="button" className="btn-brand" onClick={submit} disabled={save.isPending}><BusyLabel busy={save.isPending}>{'Save'}</BusyLabel></button></div>}
    </div>
  )
}

const BALANCE: PfUploadKind = { title: 'PF Balance Upload', path: '/api/admin/pf-balance-upload', queryKey: 'pf-balance-upload', menus: [MenuId.UploadPfData, MenuId.PfBalanceUploadMenu], withMonth: false }

export default function PfBalanceUpload() { return <PfUploadPage kind={BALANCE} /> }
