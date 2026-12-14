import { useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { DataTable, FlashBar, PageHeader, useFlash } from '@/components/admin'
import { Field, BusyLabel } from '@/components/ui'
import { MenuId, useMenuPermission } from '@/lib/menus'

const BASE = '/api/admin/upload-excel'
const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December']

interface Uploaded { uploadId: string; fileName: string; sheets: string[] }
interface Line { id: number; employeeCode: string; employeeName: string; employeeDesignation: string; fieldValue: string; fieldName: string; status: boolean }
interface Tab { name: string; columns: string[]; rows: string[][] }
interface NewEmployees { count: number; tabs: Tab[] }

const th = 'border border-white/40 bg-thead px-2.5 py-1.5 text-left font-semibold text-white whitespace-nowrap'
const td = 'border border-line px-2.5 py-1.5 text-ink whitespace-nowrap'

/**
 * LEGACY: Member/UploadExcelFIle.aspx (menu Upload Excel 31). 1) upload the workbook, 2) say what the sheet holds and which columns,
 * 3) read it into a grid, 4) save. The server keeps the workbook and the rows it read; "save" saves what it read last.
 */
export default function UploadExcel() {
  const perm = useMenuPermission(MenuId.UploadExcel)
  const canSave = perm.create || perm.update
  const { flash, ok, fail, error } = useFlash()

  const [file, setFile] = useState<File | null>(null)
  const [up, setUp] = useState<Uploaded | null>(null)
  const [f, setF] = useState({ infoType: '', sheet: '', field: '', codeCol: '1', valueCol: '2', incomeYear: '', month: '' })
  const [lines, setLines] = useState<Line[] | null>(null)
  const [fresh, setFresh] = useState<NewEmployees | null>(null)
  const [tab, setTab] = useState(0)

  const types = useQuery({ queryKey: ['xl-types'], queryFn: async () => (await adminApi.get<string[]>(`${BASE}/info-types`)).data })
  const fields = useQuery({
    queryKey: ['xl-fields', f.infoType], enabled: !!f.infoType,
    queryFn: async () => (await adminApi.get<string[]>(`${BASE}/fields`, { params: { infoType: f.infoType } })).data,
  })
  const years = useQuery({ queryKey: ['xl-years'], enabled: f.infoType === 'Effective Date', queryFn: async () => (await adminApi.get<string[]>(`${BASE}/income-years`)).data })

  const isNew = f.infoType === 'New Employee'
  const reset = () => { setLines(null); setFresh(null); setTab(0) }

  const upload = useMutation({
    mutationFn: async () => {
      const form = new FormData()
      form.append('file', file!)
      return (await adminApi.post<Uploaded>(`${BASE}/upload`, form)).data
    },
    onSuccess: (d) => { setUp(d); setF((s) => ({ ...s, sheet: d.sheets[0] ?? '' })); reset(); ok(`${d.fileName} uploaded.`) }, onError: fail,
  })

  const read = useMutation({
    mutationFn: async () => {
      if (isNew) return { fresh: (await adminApi.post<NewEmployees>(`${BASE}/read-new-employee`, { uploadId: up!.uploadId, workSheetName: f.sheet })).data }
      const body = {
        uploadId: up!.uploadId, workSheetName: f.sheet, infoType: f.infoType, fieldName: f.field || null,
        employeeCodeCol: Number(f.codeCol), valueCol: Number(f.valueCol), incomeYear: f.incomeYear || null, processedMonth: f.month || null,
      }
      return { lines: (await adminApi.post<Line[]>(`${BASE}/read`, body)).data }
    },
    onSuccess: (d) => { setLines(d.lines ?? null); setFresh(d.fresh ?? null); setTab(0) }, onError: fail,
  })

  const save = useMutation({
    mutationFn: async () => (await adminApi.post<{ count: number }>(`${BASE}/${isNew ? 'save-new-employee' : 'save'}`, { uploadId: up!.uploadId })).data,
    onSuccess: (d) => { ok(`Saved ${d.count} record(s).`); reset() }, onError: fail,
  })

  function submit(e: React.FormEvent) {
    e.preventDefault()
    if (!f.infoType) return error('Select the information type.')
    if (!f.sheet) return error('Select the worksheet.')
    if (!isNew) {
      if (f.infoType !== 'Effective Date' && !f.field) return error('Select the database field.')
      if (!(Number(f.codeCol) >= 1) || !(Number(f.valueCol) >= 1)) return error('Columns are counted from 1.')
      if (f.infoType === 'Effective Date' && (!f.incomeYear || !f.month)) return error('Select the income year and the month.')
    }
    read.mutate()
  }

  const set = (k: keyof typeof f, v: string) => { setF({ ...f, [k]: v, ...(k === 'infoType' ? { field: '' } : {}) }); reset() }
  const unknown = lines?.filter((l) => !l.status).length ?? 0
  const hasRows = isNew ? (fresh?.count ?? 0) > 0 : (lines?.length ?? 0) > 0

  return (
    <div>
      <PageHeader title="Upload Excel File" subtitle="Others" />
      <FlashBar flash={flash} />

      <div className="card mb-5 p-4">
        <Field label="Excel file (.xls or .xlsx, 5 MB at most)" htmlFor="xl-file">
          <input id="xl-file" type="file" accept=".xls,.xlsx" className="form-control" onChange={(e) => { setFile(e.target.files?.[0] ?? null); setUp(null); reset() }} />
        </Field>
        <button aria-busy={upload.isPending || undefined} className="btn-brand" disabled={!file || upload.isPending} onClick={() => upload.mutate()}><BusyLabel busy={upload.isPending}>{'Upload'}</BusyLabel></button>
        {up && <span className="ml-3 text-sm text-muted">{up.fileName} — {up.sheets.length} sheet(s)</span>}
      </div>

      {up && (
        <form onSubmit={submit} className="card mb-5 grid gap-x-4 p-4 sm:grid-cols-2 lg:grid-cols-3">
          <Field label="Information Type" htmlFor="xl-type">
            <select id="xl-type" className="form-control" value={f.infoType} onChange={(e) => set('infoType', e.target.value)}>
              <option value="">— Select —</option>{types.data?.map((t) => <option key={t}>{t}</option>)}
            </select>
          </Field>
          <Field label="Worksheet" htmlFor="xl-sheet">
            <select id="xl-sheet" className="form-control" value={f.sheet} onChange={(e) => set('sheet', e.target.value)}>
              {up.sheets.map((s) => <option key={s}>{s}</option>)}
            </select>
          </Field>
          {!isNew && f.infoType !== 'Effective Date' && (
            <Field label="Database Field Name" htmlFor="xl-field">
              <select id="xl-field" className="form-control" value={f.field} onChange={(e) => set('field', e.target.value)}>
                <option value="">— Select —</option>{fields.data?.map((x) => <option key={x}>{x}</option>)}
              </select>
            </Field>
          )}
          {f.infoType === 'Effective Date' && (
            <>
              <Field label="Income Year" htmlFor="xl-year">
                <select id="xl-year" className="form-control" value={f.incomeYear} onChange={(e) => set('incomeYear', e.target.value)}>
                  <option value="">— Select —</option>{years.data?.map((y) => <option key={y}>{y}</option>)}
                </select>
              </Field>
              <Field label="Month" htmlFor="xl-month">
                <select id="xl-month" className="form-control" value={f.month} onChange={(e) => set('month', e.target.value)}>
                  <option value="">— Select —</option>{MONTHS.map((m) => <option key={m}>{m}</option>)}
                </select>
              </Field>
              <Field label="Field" htmlFor="xl-eff">
                <select id="xl-eff" className="form-control" value={f.field} onChange={(e) => set('field', e.target.value)}>
                  <option value="">— Select —</option>{fields.data?.map((x) => <option key={x}>{x}</option>)}
                </select>
              </Field>
            </>
          )}
          {!isNew && f.infoType && (
            <>
              <Field label="Employee code column (1 = A)" htmlFor="xl-code"><input placeholder="1" id="xl-code" type="number" min={1} className="form-control" value={f.codeCol} onChange={(e) => set('codeCol', e.target.value)} /></Field>
              <Field label="Value column (2 = B)" htmlFor="xl-val"><input placeholder="2" id="xl-val" type="number" min={1} className="form-control" value={f.valueCol} onChange={(e) => set('valueCol', e.target.value)} /></Field>
            </>
          )}
          <div className="flex items-end gap-2 pb-4 sm:col-span-2 lg:col-span-3">
            <button aria-busy={read.isPending || undefined} className="btn-report" disabled={read.isPending}><BusyLabel busy={read.isPending}>{'Read Data'}</BusyLabel></button>
            {hasRows && canSave && <button aria-busy={save.isPending || undefined} type="button" className="btn-brand" disabled={save.isPending} onClick={() => save.mutate()}><BusyLabel busy={save.isPending}>{'Save'}</BusyLabel></button>}
          </div>
        </form>
      )}

      <p role="status" className="sr-only">{lines ? `${lines.length} line(s) read${unknown > 0 ? `, ${unknown} of them are not employees of this company` : ''}.` : fresh ? `${fresh.count} new employee(s) read.` : ''}</p>
      {lines && (
        <>
          {unknown > 0 && <div className="alert-info mb-3">{unknown} line(s) in red, marked "Not an employee", are not employees of this company; they are not saved.</div>}
          <DataTable nowrap caption="Rows read from the worksheet" head={['#', 'Employee Code', 'Name', 'Designation', 'Field', 'Value']} empty={lines.length === 0 ? 'No data found in the sheet.' : undefined}>
            {lines.map((l, i) => (
              <tr key={l.id} className={l.status ? '' : 'text-red-600'}>
                <td className="text-center">{i + 1}{!l.status && <span className="ml-1 whitespace-nowrap text-xs font-semibold text-red-600! dark:text-red-400!"><i className="bi bi-x-circle" aria-hidden="true" /> Not an employee</span>}</td>
                <td className={l.status ? '' : 'text-red-600! dark:text-red-400!'}>{l.employeeCode}</td>
                <td className={l.status ? '' : 'text-red-600! dark:text-red-400!'}>{l.employeeName}</td>
                <td className={l.status ? '' : 'text-red-600! dark:text-red-400!'}>{l.employeeDesignation}</td>
                <td className={l.status ? '' : 'text-red-600! dark:text-red-400!'}>{l.fieldName}</td>
                <td className={l.status ? '' : 'text-red-600! dark:text-red-400!'}>{l.fieldValue}</td>
              </tr>
            ))}
          </DataTable>
        </>
      )}

      {fresh && (
        <>
          <p className="mb-3 text-sm text-muted">{fresh.count} new employee(s) read.</p>
          {/* WCAG 1.4.1 / 4.1.2: the chosen sheet is said by aria-pressed, not only by the button colour */}
          <div className="mb-3 flex flex-wrap gap-2" role="group" aria-label="Sheets of the new employees">
            {fresh.tabs.map((t, i) => <button key={t.name} type="button" aria-pressed={i === tab} className={i === tab ? 'btn-brand' : 'btn-outline'} onClick={() => setTab(i)}>{i === tab && <i className="bi bi-check2" aria-hidden="true" />}{t.name}</button>)}
          </div>
          {fresh.tabs[tab] && (
            <div className="card relative overflow-x-auto" tabIndex={0} role="region" aria-label={`${fresh.tabs[tab].name} sheet (scrollable)`}>
              <table className="w-full min-w-max border-collapse text-sm">
                <caption className="sr-only">{fresh.tabs[tab].name}: new employees read from the worksheet</caption>
                <thead><tr>{fresh.tabs[tab].columns.map((c) => <th key={c} scope="col" className={th}>{c}</th>)}</tr></thead>
                <tbody>{fresh.tabs[tab].rows.map((r, i) => <tr key={i} className="even:bg-black/[0.03]">{r.map((v, j) => <td key={j} className={td}>{v}</td>)}</tr>)}</tbody>
              </table>
            </div>
          )}
        </>
      )}
    </div>
  )
}
