import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { FlashBar, PageHeader, useFlash } from '@/components/admin'
import { SkeletonCard, BusyLabel } from '@/components/ui'

interface Current { currentYear: { pfYear: string; startMonth: number; endMonth: number } | null }

/**
 * LEGACY: PFReport/PFYearUI.aspx (menus "Create PF Year" 49 and "PF Year" 51 open this one page). With a current PF year it shows "Your Current PF Year: ..." and the button "Create Next Year" (a new PF year and
 * a PF balance row for every employee that is not Resigned or Terminated); without one it asks for the Start Month and the End Month and offers "Create PF Year". The legacy page showed the two month boxes in
 * both cases (they only matter for "Create PF Year"); here they are shown only when they are used.
 */
export default function PfYear() {
  const qc = useQueryClient()
  const p49 = useMenuPermission(MenuId.CreatePfYear)
  const p51 = useMenuPermission(MenuId.PfYearMenu)
  const canSave = p49.create || p49.update || p51.create || p51.update
  const { flash, ok, fail, error } = useFlash()
  const [start, setStart] = useState('')
  const [end, setEnd] = useState('')

  const { data, isLoading } = useQuery({ queryKey: ['pf-year'], queryFn: async () => (await adminApi.get<Current>('/api/admin/pf-year')).data })
  const current = data?.currentYear ?? null

  const create = useMutation({
    mutationFn: async () => {
      const [sy, sm] = start.split('-').map(Number)
      const [ey, em] = end.split('-').map(Number)
      return (await adminApi.post<{ message: string }>('/api/admin/pf-year', { startMonth: sm, startYear: sy, endMonth: em, endYear: ey })).data
    },
    onSuccess: (d) => { ok(d.message); void qc.invalidateQueries({ queryKey: ['pf-year'] }) },
    onError: fail,
  })
  const next = useMutation({
    // the year the page shows is sent (the legacy used the label year, not the greatest one)
    mutationFn: async () => (await adminApi.post<{ message: string }>('/api/admin/pf-year/next', {}, { params: { currentYear: current?.pfYear }, timeout: 30 * 60_000 })).data,
    onSuccess: (d) => { ok(d.message); void qc.invalidateQueries({ queryKey: ['pf-year'] }) },
    onError: fail,
  })

  return (
    <div>
      <PageHeader title="PF Year" subtitle="Others" />
      <FlashBar flash={flash} />
      {isLoading ? <SkeletonCard lines={3} label="Loading the PF year…" /> : (
        <div className="card mx-auto max-w-xl space-y-4 p-6 text-center">
          {current ? (
            <>
              <p>Your Current PF Year: <b>{current.pfYear}</b></p>
              {canSave && (
                <div>
                  <button aria-busy={next.isPending || undefined} type="button" className="btn-brand" disabled={next.isPending} onClick={() => next.mutate()}><BusyLabel busy={next.isPending}>{'Create Next Year'}</BusyLabel></button>
                  {next.isPending && <p role="status" className="mt-3 text-sm text-muted">Creating the next PF year for every employee. This can take a while; please keep this page open.</p>}
                </div>
              )}
            </>
          ) : (
            <form noValidate className="space-y-4 text-left" onSubmit={(e) => { e.preventDefault(); if (!start || !end) return error('Select a PF Year .'); create.mutate() }}>
              <p className="text-center">The company has no PF year yet.</p>
              <div className="flex flex-wrap items-end gap-4">
                <div className="min-w-40 flex-1">
                  <label htmlFor="pf-start" className="form-label">Start Month</label>
                  <input placeholder="YYYY-MM" id="pf-start" type="month" className="form-control" value={start} onChange={(e) => setStart(e.target.value)} />
                </div>
                <div className="min-w-40 flex-1">
                  <label htmlFor="pf-end" className="form-label">End Month</label>
                  <input placeholder="YYYY-MM" id="pf-end" type="month" className="form-control" value={end} onChange={(e) => setEnd(e.target.value)} />
                </div>
              </div>
              {canSave && <div className="text-center"><button aria-busy={create.isPending || undefined} type="submit" className="btn-brand" disabled={create.isPending}><BusyLabel busy={create.isPending}>{'Create PF Year'}</BusyLabel></button></div>}
            </form>
          )}
        </div>
      )}
    </div>
  )
}
