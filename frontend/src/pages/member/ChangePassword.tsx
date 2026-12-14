import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { apiFor, authPath, errorMessage, logout } from '@/lib/api'
import type { Area } from '@/lib/types'
import { Field, PasswordInput, BusyLabel } from '@/components/ui'
import { PasswordChecklist, passwordRules } from '@/pages/auth/Register'

const RULES_TEXT = 'New password does not meet all the rules: 8 to 15 characters with an uppercase letter, a lowercase letter, a digit and one of @#$%^+=.'

// LEGACY: Member change password. The API ends the session afterwards ("Please login again").
export default function ChangePassword({ area = 'member' }: { area?: Area }) {
  const navigate = useNavigate()
  const [cur, setCur] = useState('')
  const [pw, setPw] = useState('')
  const [confirm, setConfirm] = useState('')
  const [errors, setErrors] = useState<{ cur?: string; pw?: string; confirm?: string }>({})
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  async function submit(e: React.FormEvent) {
    e.preventDefault()
    setError(null)
    const next: typeof errors = {}
    if (!cur) next.cur = 'Current password is required.'
    if (!passwordRules.every(([, t]) => t(pw))) next.pw = RULES_TEXT
    if (pw !== confirm) next.confirm = 'The confirmation must match the new password exactly.'
    setErrors(next)
    const order: (keyof typeof next)[] = ['cur', 'pw', 'confirm']
    const first = order.find((k) => next[k])
    if (first) {
      const count = order.filter((k) => next[k]).length
      setError(`Please correct ${count} ${count === 1 ? 'field' : 'fields'} below.`)
      document.getElementById(first === 'cur' ? 'cur' : first === 'pw' ? 'new' : 'cnf')?.focus()
      return
    }
    setBusy(true)
    try {
      await apiFor(area).post(`${authPath(area)}/change-password`, { currentPassword: cur, newPassword: pw, confirmPassword: confirm })
      await logout(area)
      navigate(area === 'admin' ? '/admin/login' : '/login', { replace: true, state: { notice: 'Your password has been changed. Please login again.' } })
    } catch (err) {
      setError(errorMessage(err))
      setBusy(false)
    }
  }

  return (
    <div>
      {/* WCAG 1.3.1 / 2.4.2: the page heading is an h1 (the page title follows it); same look as before */}
      <h1 className="mb-4 text-xl font-bold text-ink">Change Password</h1>
      <form onSubmit={submit} className="max-w-lg" noValidate>
        <div role="alert">{error && <div className="alert-danger mb-4">{error}</div>}</div>
        <Field label="Current Password" htmlFor="cur" error={errors.cur}><PasswordInput placeholder="Current Password" id="cur" autoComplete="current-password" value={cur} onChange={(e) => { setCur(e.target.value); setErrors((p) => ({ ...p, cur: undefined })) }} /></Field>
        <Field label="New Password" htmlFor="new" error={errors.pw}>
          <PasswordInput placeholder="New Password" id="new" maxLength={15} autoComplete="new-password" aria-describedby="new-hint new-rules" value={pw} onChange={(e) => { setPw(e.target.value); setErrors((p) => ({ ...p, pw: undefined })) }} />
          <p id="new-hint" className="mt-1 text-xs text-muted">8-15 characters, upper+lower+digit+special Character.</p>
          <PasswordChecklist id="new-rules" value={pw} />
        </Field>
        <Field label="Confirm New Password" htmlFor="cnf" error={errors.confirm}><PasswordInput placeholder="Confirm New Password" id="cnf" maxLength={15} autoComplete="new-password" value={confirm} onChange={(e) => { setConfirm(e.target.value); setErrors((p) => ({ ...p, confirm: undefined })) }} /></Field>
        <button aria-busy={busy || undefined} className="btn-brand" disabled={busy}><BusyLabel busy={busy}>{'Update Password'}</BusyLabel></button>
      </form>
    </div>
  )
}
