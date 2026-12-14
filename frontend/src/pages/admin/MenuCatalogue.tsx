import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { ConfirmDialog, DataTable, FlashBar, PageHeader, useFlash } from '@/components/admin'
import { Field, SkeletonTable, BusyLabel } from '@/components/ui'

interface WebMenu { menuId: number; menuName: string | null; menuLocation: string | null; parentId: number }
const empty = { id: null as number | null, menuName: '', menuLocation: '', parentId: 0 }

// LEGACY: Member/WebMenuUI.aspx (menu 8) — the catalogue of tbl_WebMenu rows. Create / Save (edit a picked row) / Delete.
// Both Create and Delete need the role's Create flag on menu 8, as legacy.
export default function MenuCatalogue() {
  const qc = useQueryClient()
  const perm = useMenuPermission(MenuId.WebMenu)
  const { flash, ok, fail, error } = useFlash()
  const [form, setForm] = useState(empty)
  const [toDelete, setToDelete] = useState<WebMenu | null>(null)

  const { data: menus = [], isLoading } = useQuery({
    queryKey: ['admin-menu-catalogue'],
    queryFn: async () => (await adminApi.get<WebMenu[]>('/api/admin/menu-catalogue')).data,
  })
  const refresh = () => Promise.all([qc.invalidateQueries({ queryKey: ['admin-menu-catalogue'] }), qc.invalidateQueries({ queryKey: ['admin-menu'] })])

  const save = useMutation({
    mutationFn: async () => (await adminApi.post<{ message: string }>('/api/admin/menu-catalogue', form)).data,
    onSuccess: (d) => { ok(d.message); setForm(empty); void refresh() },
    onError: fail,
  })
  const remove = useMutation({
    mutationFn: async (id: number) => (await adminApi.delete<{ message: string }>(`/api/admin/menu-catalogue/${id}`)).data,
    onSuccess: (d) => { ok(d.message); if (form.id === toDelete?.menuId) setForm(empty); void refresh() },
    onError: fail,
    onSettled: () => setToDelete(null),
  })

  const parentName = (id: number) => (id === 0 ? '— (menu)' : menus.find((m) => m.menuId === id)?.menuName ?? id)

  return (
    <div>
      <PageHeader title="Web Menu" subtitle="Role Management" />
      <FlashBar flash={flash} />

      {perm.create && (
        <form
          onSubmit={(e) => { e.preventDefault(); if (!form.menuName.trim()) return error('Menu name is required.'); save.mutate() }}
          className="card mb-5 grid max-w-3xl gap-x-4 p-4 sm:grid-cols-3"
        >
          <Field label="Menu Name" htmlFor="mn"><input placeholder="Menu Name" id="mn" className="form-control" maxLength={150} value={form.menuName} onChange={(e) => setForm({ ...form, menuName: e.target.value })} /></Field>
          <Field label="Menu Location" htmlFor="ml"><input placeholder="Menu Location" id="ml" className="form-control" maxLength={150} value={form.menuLocation} onChange={(e) => setForm({ ...form, menuLocation: e.target.value })} /></Field>
          <Field label="Parent" htmlFor="pid">
            <select id="pid" className="form-control" value={form.parentId} onChange={(e) => setForm({ ...form, parentId: Number(e.target.value) })}>
              <option value={0}>— none (top-level menu) —</option>
              {menus.filter((m) => m.parentId === 0 && m.menuId !== form.id).map((m) => <option key={m.menuId} value={m.menuId}>{m.menuName}</option>)}
            </select>
          </Field>
          <div className="flex gap-2 sm:col-span-3">
            <button aria-busy={save.isPending || undefined} className="btn-brand" disabled={save.isPending}><BusyLabel busy={save.isPending}>{form.id ? 'Save' : 'Create'}</BusyLabel></button>
            <button type="button" className="btn-reset" onClick={() => setForm(empty)}><i className="bi bi-arrow-counterclockwise" aria-hidden="true" /> Reset</button>
          </div>
        </form>
      )}

      {isLoading ? <SkeletonTable /> : (
        <DataTable head={['Id', 'Menu Name', 'Menu Location', 'Parent', 'Action']} empty={menus.length === 0 ? 'No menus.' : undefined}>
          {menus.map((m) => (
            <tr key={m.menuId} className={form.id === m.menuId ? 'bg-brand-soft' : ''}>
              <td>{m.menuId}</td><td>{m.menuName}</td><td className="break-all">{m.menuLocation}</td><td>{parentName(m.parentId)}</td>
              <td className="whitespace-nowrap">
                {perm.create && (
                  <>
                    <button type="button" aria-label={`Edit ${m.menuName}`} className="btn-edit compact mr-2" onClick={() => setForm({ id: m.menuId, menuName: m.menuName ?? '', menuLocation: m.menuLocation ?? '', parentId: m.parentId })}><i className="bi bi-pencil-square" aria-hidden="true" /> Edit</button>
                    <button type="button" aria-label={`Delete ${m.menuName}`} className="btn-delete compact" onClick={() => setToDelete(m)}><i className="bi bi-trash" aria-hidden="true" /> Delete</button>
                  </>
                )}
              </td>
            </tr>
          ))}
        </DataTable>
      )}

      {toDelete && (
        <ConfirmDialog title="Delete menu" message={`Are you absolutely sure you want to delete '${toDelete.menuName}'?`} busy={remove.isPending}
          onConfirm={() => remove.mutate(toDelete.menuId)} onCancel={() => setToDelete(null)} />
      )}
    </div>
  )
}
