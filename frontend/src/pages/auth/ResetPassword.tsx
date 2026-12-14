import { useState } from 'react'
import { Navigate, useLocation, useNavigate } from 'react-router-dom'
import { errorMessage, publicApi } from '@/lib/api'
import { Field, PasswordInput, BusyLabel } from '@/components/ui'
import { PasswordChecklist, passwordRules } from './Register'

/** Expired-password login -> set a new password with the resetRequestId the login returned (LEGACY: Account/ResetPassword.aspx). */
export default function ResetPassword() {
  const state = useLocation().state as { resetRequestId?: string } | null
  const navigate = useNavigate()
  const [pw, setPw] = useState('')
  const [confirm, setConfirm] = useState('')
  const [pwError, setPwError] = useState<string | undefined>()
  const [confirmError, setConfirmError] = useState<string | undefined>()
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  if (!state?.resetRequestId) return <Navigate to="/login" replace />

  async function submit(e: React.FormEvent) {
    e.preventDefault()
    setError(null)
    const pwBad = !passwordRules.every(([, t]) => t(pw))
    const confirmBad = pw !== confirm
    setPwError(pwBad ? 'Password does not meet all the rules: 8 to 15 characters with an uppercase letter, a lowercase letter, a digit and one of @#$%^+=.' : undefined)
    setConfirmError(confirmBad ? 'The confirmation must match the new password exactly.' : undefined)
    if (pwBad || confirmBad) {
      const count = Number(pwBad) + Number(confirmBad)
      setError(`Please correct ${count} ${count === 1 ? 'field' : 'fields'} below.`)
      document.getElementById(pwBad ? 'pw' : 'cpw')?.focus()
      return
    }
    setBusy(true)
    try {
      await publicApi.post('/api/auth/reset-password', { resetRequestId: state!.resetRequestId, newPassword: pw, confirmPassword: confirm })
      navigate('/login', { replace: true, state: { notice: 'Your password has been changed successfully.you can now log in  BCSHRS .' } })       // legacy ResetPasswordSuccess.aspx
    } catch (err) {
      setError(errorMessage(err))
      setBusy(false)
    }
  }

  return (
    <form onSubmit={submit} className="card mx-auto max-w-md p-8" noValidate>
      <h1 className="mb-1 text-2xl font-bold text-ink">Set a new password</h1>
      <p className="mb-6 text-sm text-muted">Your password has expired. Choose a new one to continue.</p>
      {error && <div className="alert-danger mb-4" role="alert">{error}</div>}
      <Field label="New password" htmlFor="pw" error={pwError}>
        <PasswordInput placeholder="New Password" id="pw" autoComplete="new-password" aria-describedby="pw-rules" value={pw} onChange={(e) => { setPw(e.target.value); setPwError(undefined) }} maxLength={15} />
        <PasswordChecklist id="pw-rules" value={pw} />
      </Field>
      <Field label="Confirm password" htmlFor="cpw" error={confirmError}>
        <PasswordInput placeholder="Confirm Password" id="cpw" autoComplete="new-password" value={confirm} onChange={(e) => { setConfirm(e.target.value); setConfirmError(undefined) }} maxLength={15} />
      </Field>
      <button aria-busy={busy || undefined} type="submit" className="btn-brand w-full" disabled={busy || !pw || !confirm}><BusyLabel busy={busy}>Change password</BusyLabel></button>
    </form>
  )
}
