import { useRef, useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { FlashBar, PageHeader, useFlash } from '@/components/admin'
import { Modal } from '@/components/report'
import { BusyLabel } from '@/components/ui'

interface Filters { departments: string[]; costCenters: { costcenterName: string; costcenterCode: string }[] }
interface Person { code: string; ename: string; desig: string; dept: string; mobile: string }

/**
 * The page's own check of the text. LEGACY (script_checker.js CheckSpecialCharacter): ! @ # $ % ^ & * SPACE ( ) , ? " : { } | < > - the class contained a SPACE, so only one-word texts passed, and comma, colon and
 * question mark were refused too. Fixed on request: the legacy built the gateway URL by string concatenation (that is why such characters were feared); the server now URL-encodes every value, so only < and > (HTML
 * tags) are refused here. The server still runs the "script" pattern and the length limit.
 */
const LEGACY_SPECIAL = /[<>]/
/** A short version of the legacy "script" check (the server runs the full pattern and answers the same text). */
const LOOKS_LIKE_SCRIPT = /<\s*\/?\s*(script|iframe|object|embed|form|style|svg|img|link|meta|body|base|video|audio)|['"]\s*on\w+\s*=/i

/**
 * LEGACY: Member/InstantMessage.aspx (menu Instant Message, 41): choose All Employee / Department / Costcenter, "Add Employee" opens the list (Code, Name, Desig, Dept, Mobile No. + Select All), Ok keeps the
 * ticked employees, a text box, "Sent" sends the text by SMS ("Hello {name}, " + the text) to each of them. The chosen employees are forgotten after a send, as the legacy.
 */
export default function InstantMessage() {
  const perm = useMenuPermission(MenuId.InstantMessage)
  const { flash, ok, fail, error } = useFlash()
  const [scope, setScope] = useState<'2' | '3' | '4' | ''>('')
  const [dept, setDept] = useState('')
  const [costCenter, setCostCenter] = useState('')
  const [list, setList] = useState<Person[] | null>(null)
  const [ticked, setTicked] = useState<Set<string>>(new Set())
  const [chosen, setChosen] = useState<Person[]>([])
  const [message, setMessage] = useState('')
  const [find, setFind] = useState('')
  const addButton = useRef<HTMLButtonElement>(null)

  const { data: filters } = useQuery({ queryKey: ['instant-message-filters'], queryFn: async () => (await adminApi.get<Filters>('/api/admin/instant-message/filters')).data })
  const firstDept = filters?.departments[0] ?? ''
  const firstCc = filters?.costCenters[0]?.costcenterCode ?? ''

  const load = useMutation({
    mutationFn: async () => {
      const value = scope === '3' ? (dept || firstDept) : scope === '4' ? (costCenter || firstCc) : ''
      return (await adminApi.get<Person[]>('/api/admin/instant-message/employees', { params: { type: scope, value } })).data
    },
    onSuccess: (people) => { setFind(''); setTicked(new Set(chosen.map((p) => p.code))); setList(people) },
    onError: fail,
  })
  const send = useMutation({
    mutationFn: async () => (await adminApi.post<{ message: string }>('/api/admin/instant-message/send', { employeeCodes: chosen.map((p) => p.code), message })).data,
    onSuccess: (d) => ok(d.message),
    onError: fail,
    onSettled: () => setChosen([]),                                      // the legacy emptied the list while it read it
  })

  const addEmployee = () => { if (!scope) return error('Select report type.'); load.mutate() }
  const submit = () => {
    if (chosen.length < 1) return error('Select employee.')
    if (LOOKS_LIKE_SCRIPT.test(message)) return error('Great! you entered script.')
    if (LEGACY_SPECIAL.test(message)) return error('Special characters are not allowed.')
    send.mutate()
  }
  const shown = (list ?? []).filter((p) => `${p.code} ${p.ename} ${p.desig} ${p.dept} ${p.mobile}`.toLowerCase().includes(find.toLowerCase()))
  const allShownTicked = shown.length > 0 && shown.every((p) => ticked.has(p.code))
  const toggle = (code: string, on: boolean) => setTicked((s) => { const n = new Set(s); if (on) n.add(code); else n.delete(code); return n })
  const toggleAll = (on: boolean) => setTicked((s) => { const n = new Set(s); shown.forEach((p) => (on ? n.add(p.code) : n.delete(p.code))); return n })
  const close = () => { setList(null); setTimeout(() => addButton.current?.focus(), 0) }
  const accept = () => { setChosen((list ?? []).filter((p) => ticked.has(p.code))); close() }

  return (
    <div>
      <PageHeader title="Instant Message" subtitle="Component Mgmt" />
      <FlashBar flash={flash} />
      <div className="card max-w-3xl space-y-4 p-4">
        <fieldset>
          <legend className="form-label">Select employees</legend>
          <div className="flex flex-wrap gap-x-6 gap-y-2">
            {([['2', 'All Employee'], ['3', 'Department'], ['4', 'Costcenter']] as const).map(([v, label]) => (
              <label key={v} className="flex items-center gap-2"><input type="radio" name="selectEmployee" value={v} checked={scope === v} onChange={() => setScope(v)} /> {label}</label>
            ))}
          </div>
        </fieldset>
        {scope === '3' && (
          <div>
            <label htmlFor="im-dept" className="form-label">Dept:</label>
            <select id="im-dept" className="form-control" value={dept || firstDept} onChange={(e) => setDept(e.target.value)}>
              {filters?.departments.map((d) => <option key={d} value={d}>{d}</option>)}
            </select>
          </div>
        )}
        {scope === '4' && (
          <div>
            <label htmlFor="im-cc" className="form-label">Costcenter:</label>
            <select id="im-cc" className="form-control" value={costCenter || firstCc} onChange={(e) => setCostCenter(e.target.value)}>
              {filters?.costCenters.map((c) => <option key={c.costcenterCode} value={c.costcenterCode}>{c.costcenterName}</option>)}
            </select>
          </div>
        )}
        <div className="flex flex-wrap items-center gap-3">
          <span>Select Employee</span>
          <button aria-busy={load.isPending || undefined} type="button" ref={addButton} className="btn-report" onClick={addEmployee} disabled={load.isPending}><BusyLabel busy={load.isPending}>{'Add Employee'}</BusyLabel></button>
          <span role="status" className="text-sm text-muted">{chosen.length > 0 ? `${chosen.length} employee${chosen.length === 1 ? '' : 's'} selected` : ''}</span>
        </div>
        <div>
          <label htmlFor="im-text" className="form-label">Message</label>
          <textarea placeholder="Message" id="im-text" className="form-control" rows={5} maxLength={999} value={message} onChange={(e) => setMessage(e.target.value)} />
        </div>
        {perm.create || perm.update ? <button aria-busy={send.isPending || undefined} type="button" className="btn-brand" onClick={submit} disabled={send.isPending}><BusyLabel busy={send.isPending}>{'Sent'}</BusyLabel></button> : null}
      </div>

      {list && (
        <Modal title="Select employees to message" onClose={close} wide>
          <div className="flex flex-wrap items-center justify-between gap-3 p-3 text-sm text-ink">
            <div className="flex items-center gap-2">
              <label htmlFor="im-find">Search:</label>
              <input placeholder="Search employee" id="im-find" className="form-control w-56" value={find} onChange={(e) => setFind(e.target.value)} />
            </div>
            <span role="status">{ticked.size} selected</span>
          </div>
          <div className="min-h-0 flex-1 overflow-auto px-3">
            <table className="w-full border-collapse text-sm">
              <caption className="sr-only">Employees. Tick the employees who get the message.</caption>
              <thead className="sticky top-0">
                <tr>
                  {['Code', 'Name', 'Desig', 'Dept', 'Mobile No.'].map((h) => <th key={h} scope="col" className="border border-white/40 bg-thead px-3 py-2 text-left font-semibold text-white">{h}</th>)}
                  <th scope="col" className="border border-white/40 bg-thead px-3 py-2 text-left font-semibold text-white">
                    <label className="flex items-center gap-2">Select All <input type="checkbox" checked={allShownTicked} onChange={(e) => toggleAll(e.target.checked)} /></label>
                  </th>
                </tr>
              </thead>
              <tbody>
                {shown.map((p) => (
                  <tr key={p.code} className="even:bg-black/[0.03]">
                    <td className="border border-line px-3 py-1.5">{p.code}</td>
                    <td className="border border-line px-3 py-1.5">{p.ename}</td>
                    <td className="border border-line px-3 py-1.5">{p.desig}</td>
                    <td className="border border-line px-3 py-1.5">{p.dept}</td>
                    <td className="border border-line px-3 py-1.5">{p.mobile}</td>
                    <td className="border border-line px-3 py-1.5 text-center"><input type="checkbox" aria-label={`Select ${p.ename}`} checked={ticked.has(p.code)} onChange={(e) => toggle(p.code, e.target.checked)} /></td>
                  </tr>
                ))}
                {shown.length === 0 && <tr><td colSpan={6} className="border border-line px-3 py-3 text-center text-muted">No matching records found</td></tr>}
              </tbody>
            </table>
          </div>
          <div className="flex justify-end gap-3 p-3">
            <button type="button" className="btn-brand" onClick={accept}>Ok</button>
            <button type="button" className="btn-report" onClick={close}>Close</button>
          </div>
        </Modal>
      )}
    </div>
  )
}
