import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { DataTable, FlashBar, PageHeader, useFlash } from '@/components/admin'
import { SkeletonTable, BusyLabel } from '@/components/ui'

interface Group { id: number; groupId: string; groupName: string }
interface Row { componentCode: string; componentName: string; selected: boolean }
interface Payload { groups: Group[]; components: Row[] }

/**
 * LEGACY: SalaryComp/SalaryComponentMapping.aspx (no menu of its own; here the flags of menu 37): choose a group, tick its components, Save. The legacy label of the group list is "Role Name:"
 * (a leftover of the page it was copied from) and its first item is "Other". A component can be in one group only; one that is in another group makes the save fail.
 */
export interface MappingKind { title: string; caption: string; path: string; queryKey: string; menuId: number; resetsGroup: boolean }

/** The page of 8.2 (salary) and 8.4 (deduction). The deduction page went back to "Other" after a save (its reset()); the salary page stayed on the group. */
export function ComponentMappingPage({ kind }: { kind: MappingKind }) {
  const qc = useQueryClient()
  const perm = useMenuPermission(kind.menuId)
  const { flash, ok, fail, error } = useFlash()
  const [groupId, setGroupId] = useState('')
  const [rows, setRows] = useState<Row[]>([])

  const { data, isLoading } = useQuery({
    queryKey: [kind.queryKey, groupId],
    queryFn: async () => (await adminApi.get<Payload>(kind.path, { params: { groupId } })).data,
  })
  useEffect(() => { if (data) setRows(data.components) }, [data])

  const save = useMutation({
    mutationFn: async () => (await adminApi.post(kind.path, { groupId, componentCodes: rows.filter((r) => r.selected).map((r) => r.componentCode) })).data,
    onSuccess: () => { ok('Success.'); if (kind.resetsGroup) setGroupId(''); void qc.invalidateQueries({ queryKey: [kind.queryKey] }) },
    onError: fail,
  })

  const submit = () => (groupId ? save.mutate() : error('Select a group.'))
  const canSave = perm.create || perm.update

  return (
    <div>
      <PageHeader title={kind.title} subtitle="Component Mgmt" actions={canSave && <button aria-busy={save.isPending || undefined} type="button" className="btn-brand" disabled={save.isPending || isLoading} onClick={submit}><BusyLabel busy={save.isPending}>{'Save'}</BusyLabel></button>} />
      <FlashBar flash={flash} />
      <div className="mb-4 max-w-md">
        <label htmlFor="map-group" className="form-label">Role Name</label>
        <select id="map-group" className="form-control" value={groupId} onChange={(e) => setGroupId(e.target.value)}>
          <option value="">Other</option>
          {data?.groups.map((g) => <option key={g.id} value={g.groupId}>{g.groupName}</option>)}
        </select>
      </div>
      {isLoading ? <SkeletonTable /> : (
        <DataTable caption={kind.caption} head={['Select', 'Component Code', 'Component Name']} empty={rows.length === 0 ? 'No components.' : undefined}>
          {rows.map((r) => (
            <tr key={r.componentCode}>
              <td><input type="checkbox" aria-label={`Select ${r.componentName}`} checked={r.selected} disabled={!canSave} onChange={(e) => setRows(rows.map((x) => x.componentCode === r.componentCode ? { ...x, selected: e.target.checked } : x))} /></td>
              <td>{r.componentCode}</td>
              <td>{r.componentName}</td>
            </tr>
          ))}
        </DataTable>
      )}
    </div>
  )
}

const SALARY: MappingKind = { title: 'Salary Component Mapping', caption: 'Salary components of the group', path: '/api/admin/salary-components/mapping', queryKey: 'salary-component-mapping', menuId: MenuId.SalaryCompGrouping, resetsGroup: false }

export default function SalaryComponentMapping() { return <ComponentMappingPage kind={SALARY} /> }
