import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { ConfirmDialog, DataTable, FlashBar, PageHeader, useFlash } from '@/components/admin'
import { Field, SkeletonTable, BusyLabel } from '@/components/ui'

interface Assignment { userRoleId: number; userName: string; roleId: string; roleName: string; companyProfileId: number; companyName: string; companyCode: string }
interface Payload {
  assignments: Assignment[]
  roles: { id: string; name: string }[]
  users: { userName: string; fullName: string }[]
  companies: { id: number; companyCode: string; cname: string; type: string }[]
}
const empty = { id: null as number | null, userName: '', roleId: '', companyId: '' }

// LEGACY: Member/UserInRole.aspx (menu 5) — give an admin (TT_USERS) a role in a company; edit or remove an assignment.
export default function UserRoleAssignment() {
  const qc = useQueryClient()
  const perm = useMenuPermission(MenuId.UserRoles)
  const { flash, ok, fail, error } = useFlash()
  const [form, setForm] = useState(empty)
  const [toDelete, setToDelete] = useState<Assignment | null>(null)

  const { data, isLoading } = useQuery({
    queryKey: ['admin-user-roles'],
    queryFn: async () => (await adminApi.get<Payload>('/api/admin/user-role-assignment')).data,
  })
  const refresh = () => qc.invalidateQueries({ queryKey: ['admin-user-roles'] })

  const save = useMutation({
    mutationFn: async () => (await adminApi.post<{ message: string }>('/api/admin/user-role-assignment', { id: form.id, userName: form.userName, roleId: form.roleId, companyId: Number(form.companyId) })).data,
    onSuccess: (d) => { ok(d.message); setForm(empty); void refresh() }, onError: fail,
  })
  const remove = useMutation({
    mutationFn: async (id: number) => (await adminApi.delete<{ message: string }>(`/api/admin/user-role-assignment/${id}`)).data,
    onSuccess: (d) => { ok(d.message); void refresh() }, onError: fail, onSettled: () => setToDelete(null),
  })

  return (
    <div>
      <PageHeader title="User Role Assignment" subtitle="Role Management" />
      <FlashBar flash={flash} />

      {(perm.create || perm.update) && data && (
        <form onSubmit={(e) => { e.preventDefault(); if (!form.userName || !form.roleId || !form.companyId) return error('Select user, role and company.'); save.mutate() }}
          className="card mb-5 grid gap-x-4 p-4 sm:grid-cols-3">
          <Field label="User Name" htmlFor="u">
            <select id="u" className="form-control" value={form.userName} onChange={(e) => setForm({ ...form, userName: e.target.value })}>
              <option value="">— Select user —</option>
              {data.users.map((u) => <option key={u.userName} value={u.userName}>{u.userName}{u.fullName ? ` — ${u.fullName}` : ''}</option>)}
            </select>
          </Field>
          <Field label="Role" htmlFor="r">
            <select id="r" className="form-control" value={form.roleId} onChange={(e) => setForm({ ...form, roleId: e.target.value })}>
              <option value="">— Select role —</option>
              {data.roles.map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}
            </select>
          </Field>
          <Field label="Company" htmlFor="c">
            <select id="c" className="form-control" value={form.companyId} onChange={(e) => setForm({ ...form, companyId: e.target.value })}>
              <option value="">— Select company —</option>
              {data.companies.map((c) => <option key={c.id} value={c.id}>{c.cname} ({c.companyCode})</option>)}
            </select>
          </Field>
          <div className="flex gap-2 sm:col-span-3">
            <button aria-busy={save.isPending || undefined} className="btn-brand" disabled={save.isPending}><BusyLabel busy={save.isPending}>{form.id ? 'Save' : 'Assign'}</BusyLabel></button>
            <button type="button" className="btn-reset" onClick={() => setForm(empty)}><i className="bi bi-arrow-counterclockwise" aria-hidden="true" /> Reset</button>
          </div>
        </form>
      )}

      {isLoading ? <SkeletonTable /> : (
        <DataTable head={['User Name', 'Role', 'Company', 'Action']} empty={data?.assignments.length === 0 ? 'No assignments.' : undefined}>
          {data?.assignments.map((a) => (
            <tr key={a.userRoleId} className={form.id === a.userRoleId ? 'bg-brand-soft' : ''}>
              <td className="font-medium">{a.userName}</td><td>{a.roleName}</td><td>{a.companyName} ({a.companyCode})</td>
              <td className="whitespace-nowrap">
                {perm.update && <button type="button" aria-label={`Edit ${a.userName}`} className="btn-edit compact mr-2" onClick={() => setForm({ id: a.userRoleId, userName: a.userName, roleId: a.roleId, companyId: String(a.companyProfileId) })}><i className="bi bi-pencil-square" aria-hidden="true" /> Edit</button>}
                {perm.delete && <button type="button" aria-label={`Delete ${a.userName}`} className="btn-delete compact" onClick={() => setToDelete(a)}><i className="bi bi-trash" aria-hidden="true" /> Delete</button>}
              </td>
            </tr>
          ))}
        </DataTable>
      )}

      {toDelete && <ConfirmDialog title="Remove assignment" message={`Remove ${toDelete.userName} as ${toDelete.roleName} in ${toDelete.companyName}?`} confirmLabel="Remove" busy={remove.isPending}
        onConfirm={() => remove.mutate(toDelete.userRoleId)} onCancel={() => setToDelete(null)} />}
    </div>
  )
}
