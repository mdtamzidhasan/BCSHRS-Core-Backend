import { useState } from 'react'
import { Link } from 'react-router-dom'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { adminApi, errorMessage } from '@/lib/api'
import { DataTable, PageHeader, Pagination } from '@/components/admin'
import { SkeletonTable } from '@/components/ui'

interface Row {
  id: string; userName: string; email: string | null; comment: string | null
  createDate: string | null; lastLoginDate: string | null; lastActivityDate: string | null
  isApproved: boolean; isOnline: boolean; isLockedOut: boolean
}
interface Page { total: number; page: number; pageSize: number; users: Row[] }

interface Kind { title: string; path: string; queryKey: string; filter: 'letters' | 'status' | 'none' }

const fmt = (s: string | null) => (s ? new Date(s).toLocaleString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' }) : '')
const yesNo = (b: boolean) => (b ? 'True' : 'False')
const LETTERS = ['All', ...'ABCDEFGHIJKLMNOPQRSTUVWXYZ']

/**
 * LEGACY: the four list pages of the "User Control" menu (AdminPages/users.aspx, active_users.aspx, online_users.aspx, locked_users.aspx). Each is one grid over every member user with the columns
 * User Name (a link to the user's page), Email, Comments, Creation Date, Last Login Date, Last Activity Date, Is Active, Is Online, Is Locked Out. They differ in their filter: the name letters A - Z (and All),
 * a drop-down Active / Inactive, or none (the online users / the locked out users). The paging is new (the legacy listed all 9,000 users).
 */
function UserListPage({ kind }: { kind: Kind }) {
  const [page, setPage] = useState(1)
  const [size, setSize] = useState(20)
  const [letter, setLetter] = useState('All')
  const [status, setStatus] = useState('active')

  const { data, isLoading, error } = useQuery({
    queryKey: [kind.queryKey, page, size, letter, status], placeholderData: keepPreviousData,
    queryFn: async () => (await adminApi.get<Page>(kind.path, { params: { page, pageSize: size, ...(kind.filter === 'letters' ? { letter } : {}), ...(kind.filter === 'status' ? { status } : {}) } })).data,
  })
  const filtered = (patch: () => void) => { patch(); setPage(1) }

  return (
    <div>
      <PageHeader title={kind.title} subtitle="User Control" />

      {kind.filter === 'letters' && (
        <nav aria-label="User name filter" className="mb-4">
          <p id="ul-letters" className="form-label">User Name filter:</p>
          <ul className="flex flex-wrap gap-1" aria-labelledby="ul-letters">
            {LETTERS.map((l) => (
              <li key={l}>
                <button type="button" aria-current={l === letter ? 'true' : undefined} aria-label={l === 'All' ? 'All names' : `Names starting with ${l}`} onClick={() => filtered(() => setLetter(l))}
                  className={`min-w-9 rounded-md border border-line px-2.5 py-1 text-sm hover:bg-surface-2 ${l === letter ? 'border-brand bg-brand-soft font-semibold text-brand-ink' : 'text-ink'}`}>{l}</button>
              </li>
            ))}
          </ul>
        </nav>
      )}
      {kind.filter === 'status' && (
        <div className="mb-4 max-w-xs">
          <label htmlFor="ul-status" className="form-label">Status</label>
          <select id="ul-status" className="form-control" value={status} onChange={(e) => filtered(() => setStatus(e.target.value))}>
            <option value="active">Active</option>
            <option value="inactive">Inactive</option>
          </select>
        </div>
      )}

      {error && <div className="alert-danger mb-4" role="alert">{errorMessage(error)}</div>}
      {isLoading ? <SkeletonTable /> : (
        <DataTable nowrap caption={kind.title} head={['User Name', 'Email', 'Comments', 'Creation Date', 'Last Login Date', 'Last Activity Date', 'Is Active', 'Is Online', 'Is Locked Out']} empty={data?.total === 0 ? 'No users found.' : undefined}>
          {data?.users.map((u) => (
            <tr key={u.id}>
              <td className="font-medium"><Link to={`/admin/users/${u.id}`} className="text-brand-ink underline hover:no-underline">{u.userName}</Link></td>
              <td>{u.email}</td>
              <td>{u.comment}</td>
              <td>{fmt(u.createDate)}</td>
              <td>{fmt(u.lastLoginDate)}</td>
              <td>{fmt(u.lastActivityDate)}</td>
              <td>{yesNo(u.isApproved)}</td>
              <td>{yesNo(u.isOnline)}</td>
              <td>{yesNo(u.isLockedOut)}</td>
            </tr>
          ))}
        </DataTable>
      )}
      {data && data.total > 0 && <Pagination page={data.page} pageSize={data.pageSize} total={data.total} label={`${kind.title} pages`} onPage={setPage} onPageSize={(n) => { setSize(n); setPage(1) }} />}
    </div>
  )
}

const BY_NAME: Kind = { title: 'Users by Name', path: '/api/admin/users/by-name', queryKey: 'user-list-by-name', filter: 'letters' }
const ACTIVE: Kind = { title: 'Active / Inactive Users', path: '/api/admin/users/active', queryKey: 'user-list-active', filter: 'status' }
const ONLINE: Kind = { title: 'Online Users', path: '/api/admin/users/online', queryKey: 'user-list-online', filter: 'none' }
const LOCKED: Kind = { title: 'Locked Out Users', path: '/api/admin/users/locked', queryKey: 'user-list-locked', filter: 'none' }

export function UsersByName() { return <UserListPage kind={BY_NAME} /> }
export function ActiveUsers() { return <UserListPage kind={ACTIVE} /> }
export function OnlineUsers() { return <UserListPage kind={ONLINE} /> }
export function LockedUsers() { return <UserListPage kind={LOCKED} /> }
