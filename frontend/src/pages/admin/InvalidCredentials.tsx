import { useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { DataTable, PageHeader } from '@/components/admin'
import { Spinner, SkeletonTable } from '@/components/ui'

interface Row { id: number; userName: string; isApproved: boolean | null; isLockedOut: boolean | null; ipAddress: string | null; loginAttemptDate: string }
interface Page { total: number; page: number; pageSize: number; items: Row[] }

/** LEGACY: AdminPages/InvalidCredentials.aspx (menu 25) — failed sign-ins of your company's members. The typed password is not shown any more. */
export default function InvalidCredentials() {
  const [params, setParams] = useSearchParams()
  const [user, setUser] = useState(params.get('user') ?? '')
  const [from, setFrom] = useState(params.get('dateFrom') ?? '')
  const [to, setTo] = useState(params.get('dateTo') ?? '')
  const q = Object.fromEntries(params.entries())
  const page = Number(q.page ?? 1)

  const { data, isLoading, isFetching, error } = useQuery({
    queryKey: ['admin-invalid-credentials', q],
    queryFn: async () => (await adminApi.get<Page>('/api/admin/invalid-credentials', { params: q })).data,
    placeholderData: keepPreviousData, retry: false,
  })
  const pages = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1
  const apply = (patch: Record<string, string>) => {
    const next = new URLSearchParams(params)
    Object.entries({ page: '1', ...patch }).forEach(([k, v]) => (v ? next.set(k, v) : next.delete(k)))
    setParams(next)
  }

  return (
    <div>
      <PageHeader title="Invalid Credentials Report" subtitle="Others" />
      <form onSubmit={(e) => { e.preventDefault(); apply({ user: user.trim(), dateFrom: from, dateTo: to }) }} className="card mb-4 grid items-end gap-3 p-4 sm:grid-cols-4">
        <div><label htmlFor="ic-user" className="form-label">User name</label><input id="ic-user" className="form-control" placeholder="User name" value={user} onChange={(e) => setUser(e.target.value)} /></div>
        <div><label htmlFor="ic-from" className="form-label">From date</label><input placeholder="YYYY-MM-DD" id="ic-from" type="date" className="form-control" value={from} onChange={(e) => setFrom(e.target.value)} /></div>
        <div><label htmlFor="ic-to" className="form-label">To date</label><input placeholder="YYYY-MM-DD" id="ic-to" type="date" className="form-control" value={to} onChange={(e) => setTo(e.target.value)} /></div>
        <div className="flex items-center gap-2"><button className="btn-brand">Search</button>{isFetching && <Spinner />}</div>
      </form>

      {error ? <div className="alert-danger" role="alert">Could not load the report.</div> : isLoading ? <SkeletonTable /> : (
        <>
          <DataTable head={['User', 'Approved', 'Locked out', 'IP address', 'Attempt date']} empty={data?.items.length === 0 ? 'No failed sign-ins.' : undefined}>
            {data?.items.map((r) => (
              <tr key={r.id}><td>{r.userName}</td><td>{r.isApproved ? 'Yes' : 'No'}</td><td>{r.isLockedOut ? 'Yes' : 'No'}</td><td>{r.ipAddress}</td><td>{new Date(r.loginAttemptDate).toLocaleString()}</td></tr>
            ))}
          </DataTable>
          <div className="mt-3 flex items-center gap-3 text-sm text-muted">
            <button className="btn-report px-3 py-1" disabled={page <= 1} onClick={() => apply({ page: String(page - 1) })}>Previous</button>
            <span>Page {page} of {pages} · {data?.total ?? 0} rows</span>
            <button className="btn-report px-3 py-1" disabled={page >= pages} onClick={() => apply({ page: String(page + 1) })}>Next</button>
          </div>
        </>
      )}
    </div>
  )
}
