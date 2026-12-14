import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { ConfirmDialog, DataTable, FlashBar, PageHeader, useFlash } from '@/components/admin'
import { SkeletonTable, BusyLabel } from '@/components/ui'

interface Role { id: string; name: string; userCount: number }

// LEGACY: AdminPages/roles.aspx (menu 4) — list the roles with their user count, add a role, delete an empty one.
export default function Roles() {
  const qc = useQueryClient()
  const perm = useMenuPermission(MenuId.RoleManagement)
  const { flash, ok, fail } = useFlash()
  const [name, setName] = useState('')
  const [toDelete, setToDelete] = useState<Role | null>(null)

  const { data: roles = [], isLoading } = useQuery({
    queryKey: ['admin-roles'],
    queryFn: async () => (await adminApi.get<Role[]>('/api/admin/roles')).data,
  })

  const create = useMutation({
    mutationFn: async () => (await adminApi.post<{ message: string }>('/api/admin/roles', { roleName: name })).data,
    onSuccess: (d) => { ok(d.message); setName(''); void qc.invalidateQueries({ queryKey: ['admin-roles'] }) },
    onError: fail,
  })
  const remove = useMutation({
    mutationFn: async (r: Role) => (await adminApi.delete<{ message: string }>('/api/admin/roles', { params: { roleName: r.name } })).data,
    onSuccess: (d) => { ok(d.message); void qc.invalidateQueries({ queryKey: ['admin-roles'] }) },
    onError: fail,
    onSettled: () => setToDelete(null),
  })

  return (
    <div>
      <PageHeader title="Roles" subtitle="Role Management" />
      <FlashBar flash={flash} />

      {perm.create && (
        <form onSubmit={(e) => { e.preventDefault(); if (name.trim()) create.mutate() }} className="card mb-5 flex max-w-xl flex-wrap items-end gap-3 p-4">
          <div className="min-w-48 flex-1">
            <label htmlFor="roleName" className="form-label">New role</label>
            <input id="roleName" className="form-control" maxLength={256} value={name} onChange={(e) => setName(e.target.value)} placeholder="Role name" autoComplete="off" />
          </div>
          <button aria-busy={create.isPending || undefined} className="btn-brand" disabled={create.isPending || !name.trim()}><BusyLabel busy={create.isPending}>{<><i className="bi bi-plus-lg" /> Add role</>}</BusyLabel></button>
        </form>
      )}

      {isLoading ? <SkeletonTable /> : (
        <DataTable head={['Role', 'Users', perm.delete ? 'Action' : '']} empty={roles.length === 0 ? 'No roles yet.' : undefined}>
          {roles.map((r) => (
            <tr key={r.id}>
              <td className="font-medium">{r.name}</td>
              <td>{r.userCount}</td>
              <td>
                {perm.delete && (
                  <>
                  {/* WCAG 3.3.2 / 1.3.1: the reason a Delete is unavailable is visible text, not only a tooltip */}
                  <button type="button" aria-label={`Delete ${r.name}`} className="btn-delete compact" onClick={() => setToDelete(r)} disabled={r.userCount > 0} title={r.userCount > 0 ? 'The role still has users' : 'Delete role'}>
                    <i className="bi bi-trash" aria-hidden="true" /> Delete
                  </button>
                  {r.userCount > 0 && <span className="ml-2 text-xs text-muted">The role still has users</span>}
                  </>
                )}
              </td>
            </tr>
          ))}
        </DataTable>
      )}

      {toDelete && (
        <ConfirmDialog title="Delete role" message={`Delete the role '${toDelete.name}'? This cannot be undone.`} busy={remove.isPending}
          onConfirm={() => remove.mutate(toDelete)} onCancel={() => setToDelete(null)} />
      )}
    </div>
  )
}
