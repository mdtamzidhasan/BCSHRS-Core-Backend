import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { DataTable, PageHeader } from '@/components/admin'
import { Spinner, SkeletonTable } from '@/components/ui'
import { MenuId, useMenuPermission } from '@/lib/menus'

export interface UserRow {
  id: string; userName: string; email: string | null; employeeId: string | null; companyId: string | null
  createDate: string | null; lastLoginDate: string | null; isApproved: boolean; isLockedOut: boolean; isOnline: boolean; roles: string[]
}
interface Page { total: number; page: number; pageSize: number; roles: string[]; users: UserRow[] }

const modes = {
  all: { title: 'Users', subtitle: 'User Management', path: '/api/admin/users', edit: true },
  'by-role': { title: 'Users by Role', subtitle: 'User Management', path: '/api/admin/users/by-role', edit: true },
  'by-company': { title: 'Users by Company', subtitle: 'User Management', path: '/api/admin/users/by-company', edit: true },
} as const

const fmt = (s: string | null) => (s ? new Date(s).toLocaleString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' }) : '—')
const yesNo = (b: boolean, danger = false) => <span className={b ? (danger ? 'font-semibold text-red-600 dark:text-red-400' : 'font-semibold text-green-700 dark:text-green-400') : 'text-muted'}>{b ? 'Yes' : 'No'}</span>
const center = 'text-center'

/**
 * LEGACY: the user grids — Add User list (menu 15, search + filters), users_by_role.aspx (menu 14, role filter) and
 * users_by_company.aspx (menu 21, the admin's company). One screen, three scopes; the filters live in the URL.
 */
export default function Users({ mode }: { mode: keyof typeof modes }) {
  const cfg = modes[mode]
  const canCreate = useMenuPermission(MenuId.AddUser).create
  const [params, setParams] = useSearchParams()
  const [search, setSearch] = useState(params.get('search') ?? '')
  const q = Object.fromEntries(params.entries())
  const page = Number(q.page ?? 1)

  const { data, isLoading, isFetching } = useQuery({
    queryKey: ['admin-users', mode, q],
    queryFn: async () => (await adminApi.get<Page>(cfg.path, { params: q })).data,
    placeholderData: keepPreviousData,
  })

  const set = (patch: Record<string, string>) => {
    const next = new URLSearchParams(params)
    Object.entries({ page: '1', ...patch }).forEach(([k, v]) => (v ? next.set(k, v) : next.delete(k)))
    setParams(next)
  }
  const pages = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1

  return (
    <div>
      <PageHeader title={cfg.title} subtitle={cfg.subtitle} actions={canCreate ? <Link to="/admin/users/new" className="btn-brand">Add user</Link> : undefined} />

      <form onSubmit={(e) => { e.preventDefault(); set({ search: search.trim() }) }} className="card mb-4 grid items-end gap-3 p-4 sm:grid-cols-2 lg:grid-cols-6">
        <div className="lg:col-span-2">
          <label htmlFor="users-search" className="form-label">Search (username or employee ID)</label>
          <input id="users-search" className="form-control" placeholder="Username or Employee ID" value={search} onChange={(e) => setSearch(e.target.value)} />
        </div>
        <select className="form-control" aria-label="Role" value={q.role ?? ''} onChange={(e) => set({ role: e.target.value })}>
          <option value="">All roles</option>
          {data?.roles.map((r) => <option key={r}>{r}</option>)}
        </select>
        <select className="form-control" aria-label="Status" value={q.status ?? ''} onChange={(e) => set({ status: e.target.value })}>
          <option value="">Any status</option><option value="active">Active</option><option value="inactive">Inactive</option>
        </select>
        <select className="form-control" aria-label="Locked" value={q.locked ?? ''} onChange={(e) => set({ locked: e.target.value })}>
          <option value="">Locked or not</option><option value="1">Locked out</option><option value="0">Not locked</option>
        </select>
        <select className="form-control" aria-label="Sort" value={q.sort ?? ''} onChange={(e) => set({ sort: e.target.value })}>
          <option value="">Sort: username</option><option value="online">Sort: online</option><option value="approved">Sort: approval</option><option value="locked">Sort: locked</option>
        </select>
        <button className="btn-brand sm:col-span-2 lg:col-span-1">Search</button>
      </form>

      {isLoading ? <SkeletonTable /> : (
        <>
          <DataTable nowrap head={['User Name', 'Employee ID', 'Company', 'Email', 'Roles', 'Created', 'Last Login', 'Active', 'Online', 'Locked']} empty={data?.users.length === 0 ? 'No users found.' : undefined}>
            {data?.users.map((u) => (
              <tr key={u.id}>
                <td className="font-medium">{cfg.edit ? <Link to={`/admin/users/${u.id}`} className="text-brand-ink underline hover:no-underline">{u.userName}</Link> : u.userName}</td>
                <td>{u.employeeId ?? '—'}</td><td>{u.companyId ?? '—'}</td><td>{u.email}</td>
                <td>{u.roles.join(', ') || '—'}</td><td>{fmt(u.createDate)}</td><td>{fmt(u.lastLoginDate)}</td>
                <td className={center}>{yesNo(u.isApproved)}</td><td className={center}>{yesNo(u.isOnline)}</td><td className={center}>{yesNo(u.isLockedOut, true)}</td>
              </tr>
            ))}
          </DataTable>

          <div className="mt-4 flex items-center justify-between text-sm text-muted">
            <span>{data?.total ?? 0} user(s) {isFetching && <Spinner />}</span>
            <div className="flex items-center gap-2">
              <button className="btn-report px-3 py-1" disabled={page <= 1} onClick={() => set({ page: String(page - 1) })}>Previous</button>
              <span>Page {page} / {pages}</span>
              <button className="btn-report px-3 py-1" disabled={page >= pages} onClick={() => set({ page: String(page + 1) })}>Next</button>
            </div>
          </div>
        </>
      )}
    </div>
  )
}
