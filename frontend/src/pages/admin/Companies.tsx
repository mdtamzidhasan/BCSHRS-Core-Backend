import { useEffect, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { ConfirmDialog, DataTable, FlashBar, PageHeader, useFlash } from '@/components/admin'
import { SkeletonTable, BusyLabel } from '@/components/ui'

interface Company { id: number; companyCode: string; cname: string; type: string }
interface Draft { companyCode: string; companyName: string; domain: string }

// LEGACY: AdminPages/AddConpanies.aspx (menu 23) — one grid with inline edit and an insert row. Like legacy, only the page checks the menu.
export default function Companies() {
  const qc = useQueryClient()
  useMenuPermission(MenuId.AddCompany)
  const { flash, ok, fail, error: err } = useFlash()
  const [editId, setEditId] = useState<number | null>(null)
  const [draft, setDraft] = useState<Draft>({ companyCode: '', companyName: '', domain: 'BCSHRS1' })
  const [fresh, setFresh] = useState<Draft>({ companyCode: '', companyName: '', domain: 'BCSHRS1' })
  const [toDelete, setToDelete] = useState<Company | null>(null)
  // WCAG 2.4.3: Edit replaces the row with inputs (the focus goes to the first one); Update / Cancel put the row back and the focus returns to its Edit button
  const lastEdit = useRef<number | null>(null)
  useEffect(() => {
    if (editId === null && lastEdit.current !== null) { document.getElementById(`co-edit-${lastEdit.current}`)?.focus(); lastEdit.current = null }
  }, [editId])

  const { data, isLoading } = useQuery({
    queryKey: ['admin-companies'],
    queryFn: async () => (await adminApi.get<{ domains: string[]; companies: Company[] }>('/api/admin/companies')).data,
  })
  const domains = data?.domains ?? ['BCSHRS1', 'BCSHRS2']
  const refresh = () => qc.invalidateQueries({ queryKey: ['admin-companies'] })

  const validate = (d: Draft) => (!d.companyCode.trim() ? 'Please Enter CompanyCode' : !d.companyName.trim() ? 'Please Enter CompanyName' : null)

  const insert = useMutation({
    mutationFn: async () => (await adminApi.post<{ message: string }>('/api/admin/companies', fresh)).data,
    onSuccess: (d) => { ok(d.message); setFresh({ companyCode: '', companyName: '', domain: 'BCSHRS1' }); void refresh() },
    onError: fail,
  })
  const update = useMutation({
    mutationFn: async (id: number) => (await adminApi.put<{ message: string }>(`/api/admin/companies/${id}`, draft)).data,
    onSuccess: (d) => { ok(d.message); setEditId(null); void refresh() },
    onError: fail,
  })
  const remove = useMutation({
    mutationFn: async (id: number) => (await adminApi.delete<{ message: string }>(`/api/admin/companies/${id}`)).data,
    onSuccess: (d) => { ok(d.message); void refresh() },
    onError: fail,
    onSettled: () => setToDelete(null),
  })


  return (
    <div>
      <PageHeader title="Add Companies" subtitle="Others" />
      <FlashBar flash={flash} />

      {isLoading ? <SkeletonTable /> : (
        <DataTable head={['Company Code', 'Company Name', 'Business Domain', 'Action']}>
          {data?.companies.map((c) => editId === c.id ? (
            <tr key={c.id}>
              <td><input placeholder="Company code" autoFocus className="form-control" aria-label="Company code" maxLength={10} value={draft.companyCode} onChange={(e) => setDraft({ ...draft, companyCode: e.target.value })} /></td>
              <td><input placeholder="Company name" className="form-control" aria-label="Company name" maxLength={150} value={draft.companyName} onChange={(e) => setDraft({ ...draft, companyName: e.target.value })} /></td>
              <td>
                <select className="form-control" aria-label="Business domain" value={draft.domain} onChange={(e) => setDraft({ ...draft, domain: e.target.value })}>
                  {[...new Set([...domains, c.type].filter(Boolean))].map((d) => <option key={d}>{d}</option>)}
                </select>
              </td>
              <td className="whitespace-nowrap">
                <button type="button" className="btn-brand mr-2 px-3 py-1" disabled={update.isPending} onClick={() => { const m = validate(draft); m ? err(m) : update.mutate(c.id) }}>Update</button>
                <button type="button" className="btn-cancel compact" onClick={() => setEditId(null)}><i className="bi bi-x-circle" aria-hidden="true" /> Cancel</button>
              </td>
            </tr>
          ) : (
            <tr key={c.id}>
              <td>{c.companyCode}</td><td>{c.cname}</td><td>{c.type}</td>
              <td className="whitespace-nowrap">
                <button type="button" id={`co-edit-${c.id}`} aria-label={`Edit ${c.cname || c.companyCode}`} className="btn-edit compact mr-2" onClick={() => { lastEdit.current = c.id; setEditId(c.id); setDraft({ companyCode: c.companyCode ?? '', companyName: c.cname ?? '', domain: c.type ?? 'BCSHRS1' }) }}><i className="bi bi-pencil-square" aria-hidden="true" /> Edit</button>
                <button type="button" aria-label={`Delete ${c.cname || c.companyCode}`} className="btn-delete compact" onClick={() => setToDelete(c)}><i className="bi bi-trash" aria-hidden="true" /> Delete</button>
              </td>
            </tr>
          ))}
          <tr className="bg-surface-2">
            <td><input className="form-control" maxLength={10} placeholder="Code" aria-label="New company code" value={fresh.companyCode} onChange={(e) => setFresh({ ...fresh, companyCode: e.target.value })} /></td>
            <td><input className="form-control" maxLength={150} placeholder="Name" aria-label="New company name" value={fresh.companyName} onChange={(e) => setFresh({ ...fresh, companyName: e.target.value })} /></td>
            <td>
              <select className="form-control" aria-label="New company domain" value={fresh.domain} onChange={(e) => setFresh({ ...fresh, domain: e.target.value })}>
                {domains.map((d) => <option key={d}>{d}</option>)}
              </select>
            </td>
            <td><button aria-busy={insert.isPending || undefined} className="btn-brand px-3 py-1" disabled={insert.isPending} onClick={() => { const m = validate(fresh); m ? err(m) : insert.mutate() }}><BusyLabel busy={insert.isPending}>{'Insert'}</BusyLabel></button></td>
          </tr>
        </DataTable>
      )}

      {toDelete && (
        <ConfirmDialog title="Delete company" message={`Delete '${toDelete.cname}' (${toDelete.companyCode})?`} busy={remove.isPending}
          onConfirm={() => remove.mutate(toDelete.id)} onCancel={() => setToDelete(null)} />
      )}
    </div>
  )
}
