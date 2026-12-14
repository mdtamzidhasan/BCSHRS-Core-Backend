import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { ConfirmDialog, DataTable, FlashBar, PageHeader, useFlash } from '@/components/admin'
import { Field, SkeletonTable, BusyLabel } from '@/components/ui'

interface WebEvent { webEventId: number; formName: string | null; actionName: string | null; description: string | null }
const empty = { id: null as number | null, formName: '', actionName: '', description: '' }

// LEGACY: Member/WebEnvetUI.aspx (menu 6) — the catalogue of web events (the report / action codes a role can be granted).
export default function WebEvents() {
  const qc = useQueryClient()
  const perm = useMenuPermission(MenuId.WebEvent)
  const { flash, ok, fail, error } = useFlash()
  const [form, setForm] = useState(empty)
  const [toDelete, setToDelete] = useState<WebEvent | null>(null)

  const { data: events = [], isLoading } = useQuery({
    queryKey: ['admin-web-events'],
    queryFn: async () => (await adminApi.get<WebEvent[]>('/api/admin/web-events')).data,
  })
  const refresh = () => qc.invalidateQueries({ queryKey: ['admin-web-events'] })

  const save = useMutation({
    mutationFn: async () => (await adminApi.post<{ message: string }>('/api/admin/web-events', form)).data,
    onSuccess: (d) => { ok(d.message); setForm(empty); void refresh() }, onError: fail,
  })
  const remove = useMutation({
    mutationFn: async (id: number) => (await adminApi.delete<{ message: string }>(`/api/admin/web-events/${id}`)).data,
    onSuccess: (d) => { ok(d.message); void refresh() }, onError: fail, onSettled: () => setToDelete(null),
  })

  return (
    <div>
      <PageHeader title="Web Event" subtitle="Role Management" />
      <FlashBar flash={flash} />

      {(perm.create || perm.update) && (
        <form onSubmit={(e) => { e.preventDefault(); if (!form.formName.trim()) return error('Form name is required.'); save.mutate() }} className="card mb-5 grid gap-x-4 p-4 sm:grid-cols-3">
          <Field label="Form Name" htmlFor="fn"><input placeholder="Form Name" id="fn" className="form-control" maxLength={100} value={form.formName} onChange={(e) => setForm({ ...form, formName: e.target.value })} /></Field>
          <Field label="Action Name" htmlFor="an"><input placeholder="Action Name" id="an" className="form-control" maxLength={100} value={form.actionName} onChange={(e) => setForm({ ...form, actionName: e.target.value })} /></Field>
          <Field label="Description" htmlFor="ds"><input placeholder="Description" id="ds" className="form-control" maxLength={100} value={form.description} onChange={(e) => setForm({ ...form, description: e.target.value })} /></Field>
          <div className="flex gap-2 sm:col-span-3">
            <button aria-busy={save.isPending || undefined} className="btn-brand" disabled={save.isPending}><BusyLabel busy={save.isPending}>{form.id ? 'Save' : 'Create'}</BusyLabel></button>
            <button type="button" className="btn-reset" onClick={() => setForm(empty)}><i className="bi bi-arrow-counterclockwise" aria-hidden="true" /> Reset</button>
          </div>
        </form>
      )}

      {isLoading ? <SkeletonTable /> : (
        <DataTable head={['Id', 'Form Name', 'Action Name', 'Description', 'Action']} empty={events.length === 0 ? 'No web events.' : undefined}>
          {events.map((w) => (
            <tr key={w.webEventId} className={form.id === w.webEventId ? 'bg-brand-soft' : ''}>
              <td>{w.webEventId}</td><td>{w.formName}</td><td>{w.actionName}</td><td>{w.description}</td>
              <td className="whitespace-nowrap">
                {(perm.create || perm.update) && <button type="button" aria-label={`Edit ${w.formName ?? ''} ${w.actionName ?? ''}`} className="btn-edit compact mr-2" onClick={() => setForm({ id: w.webEventId, formName: w.formName ?? '', actionName: w.actionName ?? '', description: w.description ?? '' })}><i className="bi bi-pencil-square" aria-hidden="true" /> Edit</button>}
                {perm.create && <button type="button" aria-label={`Delete ${w.formName ?? ''} ${w.actionName ?? ''}`} className="btn-delete compact" onClick={() => setToDelete(w)}><i className="bi bi-trash" aria-hidden="true" /> Delete</button>}
              </td>
            </tr>
          ))}
        </DataTable>
      )}

      {toDelete && <ConfirmDialog title="Delete web event" message={`Delete '${toDelete.formName}' (${toDelete.actionName})?`} busy={remove.isPending}
        onConfirm={() => remove.mutate(toDelete.webEventId)} onCancel={() => setToDelete(null)} />}
    </div>
  )
}
