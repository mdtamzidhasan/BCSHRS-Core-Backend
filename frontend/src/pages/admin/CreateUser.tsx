import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useMutation, useQuery } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { FlashBar, PageHeader, useFlash } from '@/components/admin'
import { Field, PasswordInput, BusyLabel } from '@/components/ui'

interface Options { companies: { id: number; companyCode: string; cname: string }[]; roles: { id: string; name: string }[] }
const empty = { userName: '', email: '', password: '', confirmPassword: '', companyId: '', roleId: '', employeeId: '', isApproved: true }

/**
 * LEGACY: AdminPages/add_user.aspx — create a member user. The employee id and e-mail must match an employee of the company
 * (the API checks it); only the "member" role exists here. The password rule is the legacy one: 8+ characters, lower, upper, digit, special.
 */
export default function CreateUser() {
  const { flash, ok, fail, error } = useFlash()
  const [form, setForm] = useState(empty)
  const set = (k: keyof typeof empty, v: string | boolean) => setForm((f) => ({ ...f, [k]: v }))

  const { data } = useQuery({ queryKey: ['admin-user-options'], queryFn: async () => (await adminApi.get<Options>('/api/admin/users/create-options')).data })
  const roleId = form.roleId || data?.roles[0]?.id || ''

  const create = useMutation({
    mutationFn: async () => (await adminApi.post<{ message: string }>('/api/admin/users', { ...form, companyId: Number(form.companyId), roleId })).data,
    onSuccess: (d) => { ok(d.message); setForm(empty) }, onError: fail,
  })

  const submit = (e: React.FormEvent) => {
    e.preventDefault()
    if (form.password !== form.confirmPassword) return error('The password and confirmation password do not match.')
    if (!/^(?=.{8,})(?=.*[a-z])(?=.*[A-Z])(?=.*\d)(?=.*\W).*$/.test(form.password)) return error('Password format is not correct.')
    create.mutate()
  }

  return (
    <div>
      <PageHeader title="Add User" subtitle="User Management" actions={<Link to="/admin/users" className="btn-report">Back to users</Link>} />
      <FlashBar flash={flash} />
      {/* WCAG 3.3.2: the required fields and the password rule are said before the first try (the checks themselves are unchanged) */}
      <p id="cu-required" className="mb-3 max-w-3xl text-sm text-muted">Create user is available once User Name, Email, Password, Company and Role are filled in; Confirm Password must match Password.</p>
      <form onSubmit={submit} className="card grid max-w-3xl gap-x-4 p-5 sm:grid-cols-2">
        <Field label="User Name" htmlFor="un"><input placeholder="User Name" id="un" aria-required="true" className="form-control" maxLength={120} autoComplete="username" value={form.userName} onChange={(e) => set('userName', e.target.value)} /></Field>
        <Field label="Email" htmlFor="em"><input placeholder="Email" id="em" type="email" aria-required="true" className="form-control" maxLength={100} autoComplete="email" value={form.email} onChange={(e) => set('email', e.target.value)} /></Field>
        <Field label="Password" htmlFor="pw">
          <PasswordInput placeholder="Password" id="pw" aria-required="true" aria-describedby="pw-hint" autoComplete="new-password" value={form.password} onChange={(e) => set('password', e.target.value)} />
          <p id="pw-hint" className="mt-1 text-xs text-muted">At least 8 characters with a lowercase letter, an uppercase letter, a digit and a special character.</p>
        </Field>
        <Field label="Confirm Password" htmlFor="cp"><PasswordInput placeholder="Confirm Password" id="cp" aria-required="true" autoComplete="new-password" value={form.confirmPassword} onChange={(e) => set('confirmPassword', e.target.value)} /></Field>
        <Field label="Company" htmlFor="co">
          <select id="co" aria-required="true" className="form-control" value={form.companyId} onChange={(e) => set('companyId', e.target.value)}>
            <option value="">— Select company —</option>
            {data?.companies.map((c) => <option key={c.id} value={c.id}>{c.cname} ({c.companyCode})</option>)}
          </select>
        </Field>
        <Field label="Role" htmlFor="ro">
          <select id="ro" aria-required="true" className="form-control" value={roleId} onChange={(e) => set('roleId', e.target.value)}>
            {data?.roles.map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}
          </select>
        </Field>
        <Field label="Employee ID" htmlFor="ei"><input placeholder="Employee ID" id="ei" className="form-control" maxLength={20} value={form.employeeId} onChange={(e) => set('employeeId', e.target.value)} /></Field>
        <label className="flex items-center gap-2 self-center text-sm text-ink"><input type="checkbox" checked={form.isApproved} onChange={(e) => set('isApproved', e.target.checked)} /> Approved (can sign in)</label>
        <div className="sm:col-span-2">
          <button aria-busy={create.isPending || undefined} aria-describedby="cu-required" className="btn-brand" disabled={create.isPending || !form.userName.trim() || !form.email.trim() || !form.password || !form.companyId || !roleId}><BusyLabel busy={create.isPending}>{'Create user'}</BusyLabel></button>
        </div>
      </form>
    </div>
  )
}
