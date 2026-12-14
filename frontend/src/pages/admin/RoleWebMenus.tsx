import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { DataTable, FlashBar, PageHeader, useFlash } from '@/components/admin'
import { Spinner, BusyLabel } from '@/components/ui'

type Flag = 'active' | 'canCreate' | 'canUpdate' | 'canDelete'
interface Row { menuId: number; menuName: string | null; menuLocation: string | null; parentId: number; active: boolean; canCreate: boolean; canUpdate: boolean; canDelete: boolean }
interface Payload { roles: { id: string; name: string }[]; menus: Row[] }

const columns: [Flag, string][] = [['active', 'Can Read'], ['canCreate', 'Can Create'], ['canUpdate', 'Can Update'], ['canDelete', 'Can Delete']]

/**
 * LEGACY: Member/RoleWebMenuUI.aspx (menu 9) — pick a role and tick Can Read (= the menu is Active) / Create / Update / Delete
 * for every web menu in one matrix; Save replaces the role's rows; Reset puts the saved values back.
 */
export default function RoleWebMenus() {
  const qc = useQueryClient()
  const perm = useMenuPermission(MenuId.RoleWebMenu)
  const { flash, ok, fail, error } = useFlash()
  const [roleId, setRoleId] = useState('')
  const [rows, setRows] = useState<Row[]>([])

  const { data, isFetching } = useQuery({
    queryKey: ['admin-role-web-menus', roleId],
    queryFn: async () => (await adminApi.get<Payload>('/api/admin/role-web-menus', { params: roleId ? { roleId } : {} })).data,
  })
  useEffect(() => { if (data) setRows(data.menus) }, [data])

  const parentName = useMemo(() => new Map(data?.menus.map((m) => [m.menuId, m.menuName])), [data])

  const toggle = (menuId: number, flag: Flag) => setRows((rs) => rs.map((r) => (r.menuId === menuId ? { ...r, [flag]: !r[flag] } : r)))
  const checkAll = (flag: Flag, value: boolean) => setRows((rs) => rs.map((r) => ({ ...r, [flag]: value })))

  const save = useMutation({
    mutationFn: async () => (await adminApi.post<{ message: string }>('/api/admin/role-web-menus', {
      roleId,
      menus: rows.map((r) => ({ menuId: r.menuId, active: r.active, canCreate: r.canCreate, canUpdate: r.canUpdate, canDelete: r.canDelete })),
    })).data,
    onSuccess: (d) => { ok(d.message); void qc.invalidateQueries({ queryKey: ['admin-role-web-menus', roleId] }); void qc.invalidateQueries({ queryKey: ['admin-menu'] }) },
    onError: fail,
  })

  return (
    <div>
      <PageHeader title="Role Web Menu" subtitle="Role Management" />
      <FlashBar flash={flash} />

      <div className="card mb-5 flex max-w-xl flex-wrap items-end gap-3 p-4">
        <div className="min-w-48 flex-1">
          <label htmlFor="role" className="form-label">Role</label>
          <select id="role" className="form-control" value={roleId} onChange={(e) => setRoleId(e.target.value)}>
            <option value="">— Select role —</option>
            {data?.roles.map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}
          </select>
        </div>
        {isFetching && <Spinner />}
      </div>

      {roleId && (
        <>
          <DataTable head={['Menu', 'Parent', ...columns.map(([flag, label]) => (
            <label key={flag} className="flex items-center gap-2 whitespace-nowrap">
              <input type="checkbox" disabled={!perm.create} checked={rows.length > 0 && rows.every((r) => r[flag])} onChange={(e) => checkAll(flag, e.target.checked)} aria-label={`Select all ${label}`} /> {label}
            </label>
          ))]}>
            {rows.map((r) => (
              <tr key={r.menuId}>
                <td className="font-medium">{r.menuName}</td>
                <td className="text-muted">{r.parentId === 0 ? '—' : parentName.get(r.parentId) ?? r.parentId}</td>
                {columns.map(([flag, label]) => (
                  <td key={flag} className="text-center">
                    <input type="checkbox" checked={r[flag]} disabled={!perm.create} onChange={() => toggle(r.menuId, flag)} aria-label={`${label}: ${r.menuName}`} />
                  </td>
                ))}
              </tr>
            ))}
          </DataTable>

          {perm.create && (
            <div className="mt-4 flex gap-2">
              <button aria-busy={save.isPending || undefined} className="btn-brand" disabled={save.isPending || !roleId} onClick={() => (roleId ? save.mutate() : error('Select role.'))}><BusyLabel busy={save.isPending}>{'Save'}</BusyLabel></button>
              <button className="btn-reset" onClick={() => data && setRows(data.menus)}><i className="bi bi-arrow-counterclockwise" aria-hidden="true" /> Reset</button>
            </div>
          )}
        </>
      )}
    </div>
  )
}
