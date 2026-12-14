import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { DataTable, FlashBar, PageHeader, useFlash } from '@/components/admin'
import { SkeletonTable, BusyLabel } from '@/components/ui'

interface Group { id: number; groupId: string; groupName: string }
interface Row { componentCode: string; componentName: string; sortName: string; subCode: string; sl: string; groupId: string }
interface Payload { groups: Group[]; components: (Omit<Row, 'sl' | 'groupId'> & { sl: number; groupId: string | null })[] }

const SPECIAL = /[!@#$%^&*(),.?":{}|<>]/

/**
 * LEGACY: SalaryComp/SalCompSort.aspx (menu Sal. Comp. Sorting and Grouping, 37): every salary component of the company with its Sub Code, SL (sort number) and Group; one Save for the whole list.
 * The legacy refused special characters in Sub Code and SL ("Special characters are not allowed.") and answered "Saved Salary Component Mapping." (the text of the page).
 */
export interface SortingKind { title: string; caption: string; path: string; queryKey: string; menuId: number; firstGroup: string; saved: string }

/** The page of 8.2 (salary) and 8.4 (deduction): the same page in the legacy; only the Web API methods, the first group item ("Select" / "Other") and the success text differ. */
export function ComponentSortingPage({ kind }: { kind: SortingKind }) {
  const qc = useQueryClient()
  const perm = useMenuPermission(kind.menuId)
  const { flash, ok, fail, error } = useFlash()
  const [rows, setRows] = useState<Row[]>([])

  const { data, isLoading } = useQuery({ queryKey: [kind.queryKey], queryFn: async () => (await adminApi.get<Payload>(kind.path)).data })
  useEffect(() => { if (data) setRows(data.components.map((c) => ({ ...c, sl: String(c.sl), groupId: c.groupId ?? '' }))) }, [data])

  const save = useMutation({
    mutationFn: async () => (await adminApi.post(kind.path, { components: rows.map((r) => ({ ...r, sl: Number(r.sl), groupId: r.groupId || null })) })).data,
    onSuccess: () => { ok(kind.saved); void qc.invalidateQueries({ queryKey: [kind.queryKey] }) },
    onError: fail,
  })

  const submit = () => {
    if (rows.some((r) => SPECIAL.test(r.subCode) || SPECIAL.test(r.sl))) return error('Special characters are not allowed.')
    if (rows.some((r) => !/^-?\d+$/.test(r.sl.trim()))) return error('SL must be a whole number.')
    save.mutate()
  }
  const set = (code: string, patch: Partial<Row>) => setRows(rows.map((r) => r.componentCode === code ? { ...r, ...patch } : r))
  const canSave = perm.create || perm.update

  return (
    <div>
      <PageHeader title={kind.title} subtitle="Component Mgmt" actions={canSave && <button aria-busy={save.isPending || undefined} type="button" className="btn-brand" disabled={save.isPending || isLoading} onClick={submit}><BusyLabel busy={save.isPending}>{'Save'}</BusyLabel></button>} />
      <FlashBar flash={flash} />
      {isLoading ? <SkeletonTable /> : (
        <DataTable caption={kind.caption} head={['Code', 'Component Name', 'Short Name', 'Sub Code', 'SL', 'Group Id']} empty={rows.length === 0 ? 'No components.' : undefined}>
          {rows.map((r) => (
            <tr key={r.componentCode}>
              <td>{r.componentCode}</td>
              <td>{r.componentName}</td>
              <td>{r.sortName}</td>
              <td><input placeholder="Sub Code" className="form-control" aria-label={`Sub Code of ${r.componentName}`} value={r.subCode} disabled={!canSave} onChange={(e) => set(r.componentCode, { subCode: e.target.value })} autoComplete="off" /></td>
              <td><input placeholder="SL" className="form-control w-24" inputMode="numeric" aria-label={`SL of ${r.componentName}`} value={r.sl} disabled={!canSave} onChange={(e) => set(r.componentCode, { sl: e.target.value })} autoComplete="off" /></td>
              <td>
                <select className="form-control" aria-label={`Group of ${r.componentName}`} value={r.groupId} disabled={!canSave} onChange={(e) => set(r.componentCode, { groupId: e.target.value })}>
                  <option value="">{kind.firstGroup}</option>
                  {data?.groups.map((g) => <option key={g.id} value={g.groupId}>{g.groupName}</option>)}
                </select>
              </td>
            </tr>
          ))}
        </DataTable>
      )}
    </div>
  )
}

const SALARY: SortingKind = { title: 'Salary Component Sorting and Grouping', caption: 'Salary components', path: '/api/admin/salary-components/sorting', queryKey: 'salary-component-sorting', menuId: MenuId.SalaryCompGrouping, firstGroup: 'Select', saved: 'Saved Salary Component Mapping.' }

export default function SalaryComponentSorting() { return <ComponentSortingPage kind={SALARY} /> }
