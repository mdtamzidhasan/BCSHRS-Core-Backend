import { useEffect, useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { ConfirmDialog, FlashBar, PageHeader, useFlash } from '@/components/admin'
import { Field, SkeletonForm, BusyLabel } from '@/components/ui'

interface UserDetail {
  id: string; userName: string; email: string | null; comment: string | null; employeeId: string | null; companyId: string | null
  isApproved: boolean; isLockedOut: boolean; createDate: string | null; lastLoginDate: string | null; lastActivityDate: string | null; roles: string[]
}

/** The validators of edit_user.aspx (the server runs the same ones). */
const EMAIL = /^([\w\-.]+)@((\[[0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,3}\.)|(([\w-]+\.)+))([a-zA-Z]{2,4}|[0-9]{1,3})(\]?)$/
const COMMENT = /^[a-zA-Z0-9_ .]*$/
function editProblem(email: string, comment: string) {
  if (!email.trim()) return 'You must provide an email.'
  if (!EMAIL.test(email.trim())) return 'Please provide valid email address.'
  if (!COMMENT.test(comment)) return 'Comment is not valid.'
  return null
}

const fmt = (s: string | null) => (s ? new Date(s).toLocaleString() : '—')

// LEGACY: AdminPages/edit_user.aspx — e-mail, comment and the approval flag; Unlock User; Delete. Roles are shown, not edited here.
export default function UserEdit() {
  const { id } = useParams()
  const navigate = useNavigate()
  const qc = useQueryClient()
  const perm = useMenuPermission(MenuId.AddUser)
  const { flash, ok, error, fail } = useFlash()
  const [form, setForm] = useState({ email: '', comment: '', isApproved: false })
  const [confirmDelete, setConfirmDelete] = useState(false)

  const { data: user, isLoading } = useQuery({
    queryKey: ['admin-user', id],
    queryFn: async () => (await adminApi.get<UserDetail>(`/api/admin/users/${id}`)).data,
  })
  useEffect(() => { if (user) setForm({ email: user.email ?? '', comment: user.comment ?? '', isApproved: user.isApproved }) }, [user])

  const reload = () => Promise.all([qc.invalidateQueries({ queryKey: ['admin-user', id] }), qc.invalidateQueries({ queryKey: ['admin-users'] })])
  const save = useMutation({
    mutationFn: async () => (await adminApi.put<{ message: string }>(`/api/admin/users/${id}`, form)).data,
    onSuccess: (d) => { ok(d.message); void reload() }, onError: fail,
  })
  const unlock = useMutation({
    mutationFn: async () => (await adminApi.post<{ message: string }>(`/api/admin/users/${id}/unlock`)).data,
    onSuccess: (d) => { ok(d.message); void reload() }, onError: fail,
  })
  const remove = useMutation({
    mutationFn: async () => (await adminApi.delete<{ message: string }>(`/api/admin/users/${id}`)).data,
    onSuccess: () => { void qc.invalidateQueries({ queryKey: ['admin-users'] }); navigate('/admin/users', { replace: true }) },
    onError: (e) => { setConfirmDelete(false); fail(e) },
  })

  if (isLoading) return <SkeletonForm />
  if (!user) return <div className="alert-danger" role="alert">User not found. <Link to="/admin/users" className="underline">Back to users</Link></div>

  return (
    <div>
      <PageHeader title={user.userName} subtitle="Edit user" actions={<Link to="/admin/users" className="btn-report"><i className="bi bi-arrow-left" /> Users</Link>} />
      <FlashBar flash={flash} />

      <div className="grid gap-5 lg:grid-cols-2">
        <form noValidate onSubmit={(e) => { e.preventDefault(); const p = editProblem(form.email, form.comment); if (p) error(p); else save.mutate() }} className="card p-5">
          <Field label="Email" htmlFor="email"><input placeholder="Email" id="email" type="email" className="form-control" maxLength={256} disabled={!perm.update} value={form.email} onChange={(e) => setForm({ ...form, email: e.target.value })} /></Field>
          <Field label="Comment" htmlFor="comment"><textarea placeholder="Comment" id="comment" rows={3} className="form-control" maxLength={255} disabled={!perm.update} value={form.comment} onChange={(e) => setForm({ ...form, comment: e.target.value })} /></Field>
          <label className="mb-5 flex items-center gap-2 text-sm text-ink">
            <input type="checkbox" disabled={!perm.update} checked={form.isApproved} onChange={(e) => setForm({ ...form, isApproved: e.target.checked })} /> Approved (can sign in)
          </label>
          <div className="flex flex-wrap gap-2">
            {perm.update && <button aria-busy={save.isPending || undefined} className="btn-brand" disabled={save.isPending}><BusyLabel busy={save.isPending}>{'Update'}</BusyLabel></button>}
            {perm.update && user.isLockedOut && <button type="button" className="btn-report" disabled={unlock.isPending} onClick={() => unlock.mutate()}><i className="bi bi-unlock" /> Unlock User</button>}
            {perm.delete && <button type="button" className="btn-delete ml-auto" onClick={() => setConfirmDelete(true)}><i className="bi bi-trash" aria-hidden="true" /> Delete</button>}
          </div>
        </form>

        <div className="card p-5">
          <dl className="grid grid-cols-[9rem_1fr] gap-y-2 text-sm">
            <dt className="text-muted">Employee ID</dt><dd className="text-ink">{user.employeeId ?? '—'}</dd>
            <dt className="text-muted">Company</dt><dd className="text-ink">{user.companyId ?? '—'}</dd>
            <dt className="text-muted">Roles</dt><dd className="text-ink">{user.roles.join(', ') || '—'}</dd>
            <dt className="text-muted">Locked out</dt><dd className={user.isLockedOut ? 'font-semibold text-red-600 dark:text-red-400' : 'text-ink'}>{user.isLockedOut ? 'Yes' : 'No'}</dd>
            <dt className="text-muted">Created</dt><dd className="text-ink">{fmt(user.createDate)}</dd>
            <dt className="text-muted">Last login</dt><dd className="text-ink">{fmt(user.lastLoginDate)}</dd>
            <dt className="text-muted">Last activity</dt><dd className="text-ink">{fmt(user.lastActivityDate)}</dd>
          </dl>
        </div>
      </div>

      {confirmDelete && <ConfirmDialog title="Delete user" message={`Delete '${user.userName}' and all of their data? This cannot be undone.`} busy={remove.isPending} onConfirm={() => remove.mutate()} onCancel={() => setConfirmDelete(false)} />}
    </div>
  )
}
