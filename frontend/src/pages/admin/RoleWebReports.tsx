import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { ConfirmDialog, DataTable, FlashBar, PageHeader, useFlash } from '@/components/admin'
import { Spinner, BusyLabel } from '@/components/ui'

type Flag = 'canRead' | 'canCreate' | 'canUpdate' | 'canDelete'
interface Row { webEventId: number; formName: string | null; actionName: string | null; description: string | null; canRead: boolean; canCreate: boolean; canUpdate: boolean; canDelete: boolean }
interface Payload { roles: { id: string; name: string }[]; salaryEventIds: number[]; reports: Row[] }
const columns: [Flag, string][] = [['canRead', 'Can Read'], ['canCreate', 'Can Create'], ['canUpdate', 'Can Update'], ['canDelete', 'Can Delete']]

/**
 * LEGACY: Member/RoleWebReportUI.aspx (menu 7) — pick a role and tick Can Read / Create / Update / Delete for every web event.
 * No page gate; Save needs Create and Delete needs Delete of the Role Web Menu screen (menu 9). A role may hold only one of the
 * salary Creator / Reviewer / Approver events (the API checks it too).
 */
export default function RoleWebReports() {
  const qc = useQueryClient()
  const perm = useMenuPermission(MenuId.RoleWebMenu)
  const { flash, ok, fail, error } = useFlash()
  const [roleId, setRoleId] = useState('')
  const [rows, setRows] = useState<Row[]>([])
  const [confirmClear, setConfirmClear] = useState(false)

  const { data, isFetching } = useQuery({
    queryKey: ['admin-role-web-reports', roleId],
    queryFn: async () => (await adminApi.get<Payload>('/api/admin/role-web-reports', { params: roleId ? { roleId } : {} })).data,
  })
  useEffect(() => { if (data) setRows(data.reports) }, [data])

  const toggle = (id: number, flag: Flag) => setRows((rs) => rs.map((r) => (r.webEventId === id ? { ...r, [flag]: !r[flag] } : r)))
  const checkAll = (flag: Flag, v: boolean) => setRows((rs) => rs.map((r) => ({ ...r, [flag]: v })))
  const reload = () => qc.invalidateQueries({ queryKey: ['admin-role-web-reports'] })

  const trySave = () => {
    const salary = rows.filter((r) => data?.salaryEventIds.includes(r.webEventId) && r.canRead).length
    if (salary > 1) return error("You can't select more than one role for salary creation.")
    save.mutate()
  }
  const save = useMutation({
    mutationFn: async () => (await adminApi.post<{ message: string }>('/api/admin/role-web-reports', {
      roleId, reports: rows.map((r) => ({ webEventId: r.webEventId, canRead: r.canRead, canCreate: r.canCreate, canUpdate: r.canUpdate, canDelete: r.canDelete })),
    })).data,
    onSuccess: (d) => { ok(d.message); void reload() }, onError: fail,
  })
  const clear = useMutation({
    mutationFn: async () => (await adminApi.delete<{ message: string }>(`/api/admin/role-web-reports/${roleId}`)).data,
    onSuccess: (d) => { ok(d.message); void reload() }, onError: fail, onSettled: () => setConfirmClear(false),
  })

  return (
    <div>
      <PageHeader title="Role Web Report" subtitle="Role Management" />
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
          <DataTable head={['Form', 'Action', ...columns.map(([flag, label]) => (
            <label key={flag} className="flex items-center gap-2 whitespace-nowrap">
              <input type="checkbox" disabled={!perm.create} checked={rows.length > 0 && rows.every((r) => r[flag])} onChange={(e) => checkAll(flag, e.target.checked)} aria-label={`Select all ${label}`} /> {label}
            </label>
          ))]}>
            {rows.map((r) => (
              <tr key={r.webEventId}>
                <td className="font-medium">{r.formName}</td><td>{r.actionName}</td>
                {columns.map(([flag, label]) => (
                  <td key={flag} className="text-center"><input type="checkbox" checked={r[flag]} disabled={!perm.create} onChange={() => toggle(r.webEventId, flag)} aria-label={`${label}: ${r.actionName}`} /></td>
                ))}
              </tr>
            ))}
          </DataTable>

          <div className="mt-4 flex gap-2">
            {perm.create && <button aria-busy={save.isPending || undefined} className="btn-brand" disabled={save.isPending} onClick={trySave}><BusyLabel busy={save.isPending}>{'Save'}</BusyLabel></button>}
            <button className="btn-reset" onClick={() => data && setRows(data.reports)}><i className="bi bi-arrow-counterclockwise" aria-hidden="true" /> Reset</button>
            {perm.delete && <button className="btn-delete ml-auto" onClick={() => setConfirmClear(true)}><i className="bi bi-trash" aria-hidden="true" /> Delete all of this role</button>}
          </div>
        </>
      )}

      {confirmClear && <ConfirmDialog title="Clear role" message="Remove every web report permission of this role?" confirmLabel="Remove" busy={clear.isPending} onConfirm={() => clear.mutate()} onCancel={() => setConfirmClear(false)} />}
    </div>
  )
}
