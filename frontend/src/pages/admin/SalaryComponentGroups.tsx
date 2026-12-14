import { useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { ConfirmDialog, DataTable, FlashBar, PageHeader, useFlash } from '@/components/admin'
import { SkeletonTable, BusyLabel } from '@/components/ui'

interface Group { id: number; groupId: string; groupName: string }

/** The characters the legacy page refused: ! @ # $ % ^ & * ( ) , . ? " : { } | < > (the server checks the same, and the "script" pattern, too). */
const SPECIAL = /[!@#$%^&*(),.?":{}|<>]/

/**
 * LEGACY: SalaryComp/SalCompGroup.aspx (menu Sal Comp Group, 36): the groups a salary component can be put into. Two fields (Group Id, Group Name), Create / Save, Delete, RESET and the list of
 * the groups with an Edit button. The Edit button copies a group into the fields; the button then says "Save" (the legacy showed Save when the id was set, Create otherwise).
 */
export interface GroupsKind { title: string; caption: string; path: string; queryKey: string; menuId: number }

/** The page of 8.1 (salary) and 8.3 (deduction): the same page in the legacy, only the Web API methods differ. */
export function ComponentGroupsPage({ kind }: { kind: GroupsKind }) {
  const qc = useQueryClient()
  const perm = useMenuPermission(kind.menuId)
  const { flash, ok, fail, error } = useFlash()
  const [id, setId] = useState(0)
  const [groupId, setGroupId] = useState('')
  const [groupName, setGroupName] = useState('')
  const [confirm, setConfirm] = useState(false)
  const idInput = useRef<HTMLInputElement>(null)

  const { data: groups = [], isLoading } = useQuery({ queryKey: [kind.queryKey], queryFn: async () => (await adminApi.get<Group[]>(kind.path)).data })

  const reset = () => { setId(0); setGroupId(''); setGroupName(''); void qc.invalidateQueries({ queryKey: [kind.queryKey] }) }

  const save = useMutation({
    mutationFn: async () => (await adminApi.post(kind.path, { id, groupId, groupName })).data,
    onSuccess: () => { ok('Successful.'); reset() },
    onError: fail,
  })
  const remove = useMutation({
    mutationFn: async () => (await adminApi.post(`${kind.path}/delete`, { groupId })).data,
    onSuccess: () => { ok('Successful.'); reset() },
    onError: fail,
    onSettled: () => setConfirm(false),
  })

  const submit = () => {
    if (!groupId || !groupName) return error('Group Id and Group Name required.')
    if (SPECIAL.test(groupId) || SPECIAL.test(groupName)) return error('Special characters are not allowed.')
    save.mutate()
  }
  const askDelete = () => {
    if (!id) return error('Please select a group to delete.')
    setConfirm(true)
  }
  const edit = (g: Group) => { setId(g.id); setGroupId(g.groupId); setGroupName(g.groupName); idInput.current?.focus() }

  const canSave = id > 0 ? perm.update : perm.create
  return (
    <div>
      <PageHeader title={kind.title} subtitle="Component Mgmt" />
      <FlashBar flash={flash} />

      {(perm.create || perm.update) && (
        <form onSubmit={(e) => { e.preventDefault(); submit() }} noValidate className="card mb-5 max-w-xl space-y-3 p-4">
          <div>
            <label htmlFor="grp-id" className="form-label">Group Id</label>
            <input placeholder="Group ID" id="grp-id" ref={idInput} className="form-control" maxLength={50} value={groupId} onChange={(e) => setGroupId(e.target.value)} autoComplete="off" />
          </div>
          <div>
            <label htmlFor="grp-name" className="form-label">Group Name</label>
            <input placeholder="Group name" id="grp-name" className="form-control" maxLength={50} value={groupName} onChange={(e) => setGroupName(e.target.value)} autoComplete="off" />
          </div>
          <div className="flex flex-wrap gap-3">
            {canSave && <button aria-busy={save.isPending || undefined} type="submit" className="btn-brand" disabled={save.isPending}><BusyLabel busy={save.isPending}>{id > 0 ? 'Save' : 'Create'}</BusyLabel></button>}
            {perm.delete && <button type="button" className="btn-delete" onClick={askDelete} disabled={remove.isPending}><i className="bi bi-trash" aria-hidden="true" /> Delete</button>}
            <button type="button" className="btn-reset" onClick={reset}><i className="bi bi-arrow-counterclockwise" aria-hidden="true" /> RESET</button>
          </div>
        </form>
      )}

      {isLoading ? <SkeletonTable /> : (
        <DataTable caption={kind.caption} head={['Group Id', 'Group Name', perm.update ? 'Action' : '']} empty={groups.length === 0 ? 'No groups yet.' : undefined}>
          {groups.map((g) => (
            <tr key={g.id}>
              <td>{g.groupId}</td>
              <td>{g.groupName}</td>
              <td>{perm.update && <button type="button" className="btn-edit compact" onClick={() => edit(g)} aria-label={`Edit group ${g.groupName}`}><i className="bi bi-pencil-square" aria-hidden="true" /> Edit</button>}</td>
            </tr>
          ))}
        </DataTable>
      )}

      {confirm && (
        <ConfirmDialog title="Delete group" message="Are you absolutely sure you want to delete?" busy={remove.isPending} onConfirm={() => remove.mutate()} onCancel={() => setConfirm(false)} />
      )}
    </div>
  )
}

const SALARY: GroupsKind = { title: 'Salary Component Group', caption: 'Salary component groups', path: '/api/admin/salary-component-groups', queryKey: 'salary-component-groups', menuId: MenuId.SalaryComponentGroup }

export default function SalaryComponentGroups() { return <ComponentGroupsPage kind={SALARY} /> }
