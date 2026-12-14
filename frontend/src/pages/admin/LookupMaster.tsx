import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { ConfirmDialog, DataTable, FlashBar, PageHeader, useFlash } from '@/components/admin'
import { SkeletonTable, BusyLabel } from '@/components/ui'

const BASE = '/api/admin/employee-basic-info'
interface Bank { bankName: string; description: string }
interface Branch { bankName: string; branchName: string; description: string }
type Flash = ReturnType<typeof useFlash>

/** Salary Circle and Tax Zone: a name list with Save / Update and Delete (the API answers with the refreshed list). */
function NameList({ title, path, field, flash }: { title: string; path: 'salary-circles' | 'tax-zones'; field: 'salaryCircle' | 'taxZone'; flash: Flash }) {
  const qc = useQueryClient()
  const perm = useMenuPermission(MenuId.EmployeeBasicInfo)
  const [name, setName] = useState('')
  const [old, setOld] = useState('')
  const [toDelete, setToDelete] = useState<string | null>(null)
  const key = ['lookup', path]
  const { data = [], isLoading } = useQuery({ queryKey: key, queryFn: async () => (await adminApi.get<string[]>(`${BASE}/${path}`)).data })
  const reset = () => { setName(''); setOld('') }

  const save = useMutation({
    mutationFn: async () => (await adminApi.post<string[]>(`${BASE}/${path}`, { [field]: name.trim(), [`${field}Old`]: old })).data,
    onSuccess: (list) => { qc.setQueryData(key, list); flash.ok(`${title} saved.`); reset() }, onError: flash.fail,
  })
  const remove = useMutation({
    mutationFn: async (value: string) => (await adminApi.delete<string[]>(`${BASE}/${path}`, { params: { [field]: value } })).data,
    onSuccess: (list) => { qc.setQueryData(key, list); flash.ok(`${title} deleted.`) }, onError: flash.fail, onSettled: () => setToDelete(null),
  })

  return (
    <div className="card p-4">
      <h2 className="mb-3 text-lg font-bold text-ink">{title}</h2>
      {perm.create || perm.update ? (
        <form onSubmit={(e) => { e.preventDefault(); if (name.trim()) save.mutate() }} className="mb-4">
          <label htmlFor={`${path}-name`} className="form-label">{title}</label>
          <div className="flex flex-wrap gap-2">
          <input id={`${path}-name`} className="form-control min-w-0 flex-1 basis-48" maxLength={200} placeholder={title} value={name} onChange={(e) => setName(e.target.value)} />
          <button aria-busy={save.isPending || undefined} className="btn-brand" disabled={save.isPending}><BusyLabel busy={save.isPending}>{old ? 'Update' : 'Save'}</BusyLabel></button>
          <button type="button" className="btn-reset" onClick={reset}><i className="bi bi-arrow-counterclockwise" aria-hidden="true" /> Reset</button>
          </div>
        </form>
      ) : null}
      {isLoading ? <SkeletonTable cols={4} rows={5} /> : (
        <DataTable head={[`${title} List`, '']} empty={data.length === 0 ? 'Nothing yet.' : undefined}>
          {data.map((v) => (
            <tr key={v}>
              <td>{v}</td>
              <td className="whitespace-nowrap">
                {(perm.create || perm.update) && <button type="button" aria-label={`Edit ${v}`} className="btn-edit compact mr-2" onClick={() => { setName(v); setOld(v); document.getElementById(`${path}-name`)?.focus() }}><i className="bi bi-pencil-square" aria-hidden="true" /> Edit</button>}
                {perm.delete && <button type="button" aria-label={`Delete ${v}`} className="btn-delete compact" onClick={() => setToDelete(v)}><i className="bi bi-trash" aria-hidden="true" /> Delete</button>}
              </td>
            </tr>
          ))}
        </DataTable>
      )}
      {toDelete && <ConfirmDialog title={`Delete ${title}`} message={`Would you like to delete '${toDelete}' ${title}?`} busy={remove.isPending} onConfirm={() => remove.mutate(toDelete)} onCancel={() => setToDelete(null)} />}
    </div>
  )
}

/** Banks, and the branches of the selected bank. */
function Banks({ flash }: { flash: Flash }) {
  const qc = useQueryClient()
  const perm = useMenuPermission(MenuId.EmployeeBasicInfo)
  const [bank, setBank] = useState('')                       // the bank whose branches are shown
  const [b, setB] = useState({ name: '', description: '', old: '' })
  const [br, setBr] = useState({ name: '', description: '', old: '' })
  const [del, setDel] = useState<{ kind: 'bank' | 'branch'; name: string } | null>(null)

  const { data: banks = [], isLoading } = useQuery({ queryKey: ['lookup', 'banks'], queryFn: async () => (await adminApi.get<Bank[]>(`${BASE}/banks`)).data })
  const { data: branches = [] } = useQuery({ queryKey: ['lookup', 'branches', bank], enabled: !!bank, queryFn: async () => (await adminApi.get<Branch[]>(`${BASE}/bank-branches`, { params: { bank } })).data })
  const refresh = () => qc.invalidateQueries({ queryKey: ['lookup'] })
  const done = (msg: string, ok: boolean) => (ok ? flash.ok(msg) : flash.error('Nothing was changed.'))

  const saveBank = useMutation({
    mutationFn: async () => (await adminApi.post<{ saved: boolean }>(`${BASE}/banks`, { bankName: b.name.trim(), description: b.description, bankNameOld: b.old })).data,
    onSuccess: (d) => { done('Bank saved.', d.saved); setB({ name: '', description: '', old: '' }); void refresh() }, onError: flash.fail,
  })
  const saveBranch = useMutation({
    mutationFn: async () => (await adminApi.post<{ saved: boolean }>(`${BASE}/bank-branches`, { bankName: bank, branchName: br.name.trim(), description: br.description, branchNameOld: br.old })).data,
    onSuccess: (d) => { done('Branch saved.', d.saved); setBr({ name: '', description: '', old: '' }); void refresh() }, onError: flash.fail,
  })
  const remove = useMutation({
    mutationFn: async (x: { kind: 'bank' | 'branch'; name: string }) => x.kind === 'bank'
      ? (await adminApi.delete<{ deleted: boolean }>(`${BASE}/banks`, { params: { bankName: x.name } })).data
      : (await adminApi.delete<{ deleted: boolean }>(`${BASE}/bank-branches`, { params: { bankName: bank, branchName: x.name } })).data,
    onSuccess: (d, x) => { done(`${x.kind === 'bank' ? 'Bank' : 'Branch'} deleted.`, d.deleted); if (x.kind === 'bank' && x.name === bank) setBank(''); void refresh() },
    onError: flash.fail, onSettled: () => setDel(null),
  })
  const canEdit = perm.create || perm.update

  return (
    <>
      <div className="card p-4">
        <h2 className="mb-3 text-lg font-bold text-ink">Bank</h2>
        {canEdit && (
          <form onSubmit={(e) => { e.preventDefault(); if (b.name.trim()) saveBank.mutate() }} className="mb-4 grid gap-2">
            <label htmlFor="bank-name" className="form-label">Bank Name</label>
            <input id="bank-name" className="form-control" maxLength={200} placeholder="Bank Name" value={b.name} onChange={(e) => setB({ ...b, name: e.target.value })} />
            <label htmlFor="bank-description" className="form-label">Description</label>
            <input id="bank-description" className="form-control" maxLength={200} placeholder="Description" value={b.description} onChange={(e) => setB({ ...b, description: e.target.value })} />
            <div className="flex gap-2">
              <button aria-busy={saveBank.isPending || undefined} className="btn-brand" disabled={saveBank.isPending}><BusyLabel busy={saveBank.isPending}>{b.old ? 'Update' : 'Save'}</BusyLabel></button>
              <button type="button" className="btn-reset" onClick={() => setB({ name: '', description: '', old: '' })}><i className="bi bi-arrow-counterclockwise" aria-hidden="true" /> Reset</button>
            </div>
          </form>
        )}
        {isLoading ? <SkeletonTable cols={4} rows={5} /> : (
          <DataTable head={['Bank', 'Description', '']} empty={banks.length === 0 ? 'No banks.' : undefined}>
            {banks.map((x) => (
              <tr key={x.bankName} className={x.bankName === bank ? 'bg-brand-soft' : ''}>
                <td>{x.bankName}</td><td>{x.description}</td>
                <td className="whitespace-nowrap">
                  <button type="button" aria-label={`Branches of ${x.bankName}`} aria-pressed={x.bankName === bank} className="btn-report mr-2 px-3 py-1" onClick={() => setBank(x.bankName)}>Branches</button>
                  {canEdit && <button type="button" aria-label={`Edit ${x.bankName}`} className="btn-edit compact mr-2" onClick={() => { setB({ name: x.bankName, description: x.description, old: x.bankName }); document.getElementById('bank-name')?.focus() }}><i className="bi bi-pencil-square" aria-hidden="true" /> Edit</button>}
                  {perm.delete && <button type="button" aria-label={`Delete ${x.bankName}`} className="btn-delete compact" onClick={() => setDel({ kind: 'bank', name: x.bankName })}><i className="bi bi-trash" aria-hidden="true" /> Delete</button>}
                </td>
              </tr>
            ))}
          </DataTable>
        )}
      </div>

      <div className="card p-4">
        <h2 className="mb-3 text-lg font-bold text-ink">Branch{bank ? ` — ${bank}` : ''}</h2>
        {!bank ? <p className="text-sm text-muted">Pick a bank (Branches button) to manage its branches.</p> : (
          <>
            {canEdit && (
              <form onSubmit={(e) => { e.preventDefault(); if (br.name.trim()) saveBranch.mutate() }} className="mb-4 grid gap-2">
                <label htmlFor="branch-name" className="form-label">Branch Name</label>
                <input id="branch-name" className="form-control" maxLength={200} placeholder="Branch Name" value={br.name} onChange={(e) => setBr({ ...br, name: e.target.value })} />
                <label htmlFor="branch-description" className="form-label">Branch description</label>
                <input id="branch-description" className="form-control" maxLength={200} placeholder="Description" value={br.description} onChange={(e) => setBr({ ...br, description: e.target.value })} />
                <div className="flex gap-2">
                  <button aria-busy={saveBranch.isPending || undefined} className="btn-brand" disabled={saveBranch.isPending}><BusyLabel busy={saveBranch.isPending}>{br.old ? 'Update' : 'Save'}</BusyLabel></button>
                  <button type="button" className="btn-reset" onClick={() => setBr({ name: '', description: '', old: '' })}><i className="bi bi-arrow-counterclockwise" aria-hidden="true" /> Reset</button>
                </div>
              </form>
            )}
            <DataTable head={['Branch', 'Description', '']} empty={branches.length === 0 ? 'No branches.' : undefined}>
              {branches.map((x) => (
                <tr key={x.branchName}>
                  <td>{x.branchName}</td><td>{x.description}</td>
                  <td className="whitespace-nowrap">
                    {canEdit && <button type="button" aria-label={`Edit ${x.branchName}`} className="btn-edit compact mr-2" onClick={() => { setBr({ name: x.branchName, description: x.description, old: x.branchName }); document.getElementById('branch-name')?.focus() }}><i className="bi bi-pencil-square" aria-hidden="true" /> Edit</button>}
                    {perm.delete && <button type="button" aria-label={`Delete ${x.branchName}`} className="btn-delete compact" onClick={() => setDel({ kind: 'branch', name: x.branchName })}><i className="bi bi-trash" aria-hidden="true" /> Delete</button>}
                  </td>
                </tr>
              ))}
            </DataTable>
          </>
        )}
      </div>

      {del && <ConfirmDialog title={`Delete ${del.kind}`} message={`Would you like to delete '${del.name}' ${del.kind === 'bank' ? 'Bank' : 'Branch'}?`} busy={remove.isPending} onConfirm={() => remove.mutate(del)} onCancel={() => setDel(null)} />}
    </>
  )
}

/** LEGACY: the Salary Circle / Tax Zone / Bank / Branch dialogs of Employee Basic Info (menu 28). */
export default function LookupMaster() {
  const flash = useFlash()
  return (
    <div>
      <PageHeader title="Lookup Master" subtitle="Employee" actions={<Link to="/admin/employee-basic-info" className="btn-report">← Employee Basic Info</Link>} />
      <FlashBar flash={flash.flash} />
      <div className="grid gap-5 lg:grid-cols-2 *:min-w-0">
        <NameList title="Salary Circle" path="salary-circles" field="salaryCircle" flash={flash} />
        <NameList title="Tax Zone" path="tax-zones" field="taxZone" flash={flash} />
        <Banks flash={flash} />
      </div>
    </div>
  )
}
