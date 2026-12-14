import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { DataTable, FlashBar, PageHeader, useFlash } from '@/components/admin'
import { SkeletonTable, BusyLabel } from '@/components/ui'
import { MenuId, useMenuPermission } from '@/lib/menus'

interface Component { componentCode: string; componentName: string; section150: number }
interface Payload { options: number[]; components: Component[] }

/** LEGACY: Member/Section150Mapping.aspx (menu Section50Mapping 40): the Section 50 number of every salary component (0 = not mapped). */
export default function Section50Mapping() {
  const qc = useQueryClient()
  const perm = useMenuPermission(MenuId.Section50Mapping)
  const { flash, ok, fail } = useFlash()
  const [rows, setRows] = useState<Component[]>([])
  const [filter, setFilter] = useState('')

  const { data, isLoading } = useQuery({ queryKey: ['section50-mapping'], queryFn: async () => (await adminApi.get<Payload>('/api/admin/section50-mapping')).data })
  useEffect(() => { if (data) setRows(data.components) }, [data])

  const save = useMutation({
    mutationFn: async () => (await adminApi.post('/api/admin/section50-mapping', rows.map((r) => ({ componentCode: r.componentCode, section150: r.section150 })))).data,
    onSuccess: () => { ok('Saved Sectino 50 Information.'); void qc.invalidateQueries({ queryKey: ['section50-mapping'] }) },
    onError: fail,
  })

  const shown = rows.filter((r) => `${r.componentCode} ${r.componentName}`.toLowerCase().includes(filter.toLowerCase()))
  const canSave = perm.create || perm.update

  return (
    <div>
      <PageHeader title="Section 50 Mapping" subtitle="Others" actions={canSave && <button aria-busy={save.isPending || undefined} className="btn-brand" disabled={save.isPending || isLoading} onClick={() => save.mutate()}><BusyLabel busy={save.isPending}>{'Save'}</BusyLabel></button>} />
      <FlashBar flash={flash} />
      <input className="form-control mb-4 max-w-sm" aria-label="Search components" placeholder="Search component…" value={filter} onChange={(e) => setFilter(e.target.value)} />
      {isLoading ? <SkeletonTable /> : (
        <DataTable head={['Code', 'Salary Component', 'Section 50']} empty={shown.length === 0 ? 'No components.' : undefined}>
          {shown.map((r) => (
            <tr key={r.componentCode}>
              <td>{r.componentCode}</td>
              <td>{r.componentName}</td>
              <td>
                <select className="form-control" aria-label={`Section 50 number for ${r.componentName}`} disabled={!canSave} value={r.section150}
                  onChange={(e) => setRows(rows.map((x) => x.componentCode === r.componentCode ? { ...x, section150: Number(e.target.value) } : x))}>
                  {r.section150 === 0 && <option value={0}></option>}
                  {data?.options.map((o) => <option key={o} value={o}>{o}</option>)}
                </select>
              </td>
            </tr>
          ))}
        </DataTable>
      )}
    </div>
  )
}
