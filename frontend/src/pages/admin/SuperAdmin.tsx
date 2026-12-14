import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { ConfirmDialog, DataTable, FlashBar, PageHeader, useFlash } from '@/components/admin'
import { Field, SkeletonTable, BusyLabel } from '@/components/ui'

interface SuperAdmin { id: number; userName: string; domainName: string; isActive: boolean }
interface Payload { superAdmins: SuperAdmin[]; users: string[]; domains: string[] }
const empty = { id: null as number | null, userName: '', domain: 'BCSHRS1', isActive: true }

/**
 * LEGACY: Member/SuperAdminUI.aspx — desktop super admins (TT_SuperAdmin). No menu gate, only the admin session.
 * Like the legacy screen, a super admin saved for BCSHRS2 lands in that database and is not listed here (the list reads BCSHRS1 only).
 */
export default function SuperAdminPage() {
  const qc = useQueryClient()
  const { flash, ok, fail, error } = useFlash()
  const [form, setForm] = useState(empty)
  const [toDelete, setToDelete] = useState<SuperAdmin | null>(null)

  const { data, isLoading } = useQuery({ queryKey: ['admin-super-admin'], queryFn: async () => (await adminApi.get<Payload>('/api/admin/super-admin')).data })
  const refresh = () => qc.invalidateQueries({ queryKey: ['admin-super-admin'] })

  const save = useMutation({
    mutationFn: async () => (await adminApi.post<{ message: string }>('/api/admin/super-admin', form)).data,
    onSuccess: (d) => { ok(d.message); setForm(empty); void refresh() }, onError: fail,
  })
  const remove = useMutation({
    mutationFn: async (id: number) => (await adminApi.delete<{ message: string }>(`/api/admin/super-admin/${id}`)).data,
    onSuccess: (d) => { ok(d.message); void refresh() }, onError: fail, onSettled: () => setToDelete(null),
  })

  return (
    <div>
      <PageHeader title="Super Admin" subtitle="Others" />
      <FlashBar flash={flash} />

      <form onSubmit={(e) => { e.preventDefault(); if (!form.userName) return error('Select a user.'); save.mutate() }} className="card mb-5 grid gap-x-4 p-4 sm:grid-cols-3">
        <Field label="User Name" htmlFor="sa-user">
          <select id="sa-user" className="form-control" value={form.userName} onChange={(e) => setForm({ ...form, userName: e.target.value })}>
            <option value="">— Select user —</option>
            {data?.users.map((u) => <option key={u}>{u}</option>)}
          </select>
        </Field>
        <Field label="Domain" htmlFor="sa-domain">
          <select id="sa-domain" className="form-control" value={form.domain} onChange={(e) => setForm({ ...form, domain: e.target.value })}>
            {(data?.domains ?? ['BCSHRS1', 'BCSHRS2']).map((d) => <option key={d}>{d}</option>)}
          </select>
        </Field>
        <label className="flex items-center gap-2 self-center text-sm text-ink"><input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} /> Active</label>
        <div className="flex gap-2 sm:col-span-3">
          <button aria-busy={save.isPending || undefined} className="btn-brand" disabled={save.isPending}><BusyLabel busy={save.isPending}>{form.id ? 'Save' : 'Create'}</BusyLabel></button>
          <button type="button" className="btn-reset" onClick={() => setForm(empty)}><i className="bi bi-arrow-counterclockwise" aria-hidden="true" /> Reset</button>
        </div>
      </form>

      {isLoading ? <SkeletonTable /> : (
        <DataTable head={['User Name', 'Domain', 'Active', 'Action']} empty={data?.superAdmins.length === 0 ? 'No super admins.' : undefined}>
          {data?.superAdmins.map((s) => (
            <tr key={s.id} className={form.id === s.id ? 'bg-brand-soft' : ''}>
              <td>{s.userName}</td><td>{s.domainName}</td><td>{s.isActive ? 'Yes' : 'No'}</td>
              <td className="whitespace-nowrap">
                <button type="button" aria-label={`Edit ${s.userName}`} className="btn-edit compact mr-2" onClick={() => setForm({ id: s.id, userName: s.userName, domain: s.domainName, isActive: s.isActive })}><i className="bi bi-pencil-square" aria-hidden="true" /> Edit</button>
                <button type="button" aria-label={`Delete ${s.userName}`} className="btn-delete compact" onClick={() => setToDelete(s)}><i className="bi bi-trash" aria-hidden="true" /> Delete</button>
              </td>
            </tr>
          ))}
        </DataTable>
      )}

      {toDelete && <ConfirmDialog title="Delete super admin" message={`Delete super admin '${toDelete.userName}'?`} busy={remove.isPending} onConfirm={() => remove.mutate(toDelete.id)} onCancel={() => setToDelete(null)} />}
    </div>
  )
}
