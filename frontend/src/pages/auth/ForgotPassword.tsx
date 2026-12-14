import { useEffect, useRef, useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { authPath, errorMessage, publicApi } from '@/lib/api'
import type { Area, ChannelInfo } from '@/lib/types'
import { Field, PasswordInput, BusyLabel } from '@/components/ui'
import { PasswordChecklist, passwordRules } from './Register'

type Step =
  | { n: 'user' }
  | { n: 'choose'; challengeId: string; channels: ChannelInfo[] }
  | { n: 'code'; challengeId: string; channel: string }
  | { n: 'reset'; resetRequestId: string }

const RULES_TEXT = 'Password does not meet all the rules: 8 to 15 characters with an uppercase letter, a lowercase letter, a digit and one of @#$%^+=.'

// LEGACY: ResetPassword.aspx "Recover Password" wizard + Account/ResetPassword.aspx — all four steps on one page.
export default function ForgotPassword({ area = 'member' }: { area?: Area }) {
  const base = authPath(area)
  const loginPath = area === 'admin' ? '/admin/login' : '/login'
  const navigate = useNavigate()
  const [step, setStep] = useState<Step>({ n: 'user' })
  const [userName, setUserName] = useState('')
  const [channel, setChannel] = useState('')
  const [code, setCode] = useState('')
  const [pw, setPw] = useState('')
  const [confirm, setConfirm] = useState('')
  const [pwError, setPwError] = useState<string | undefined>()
  const [confirmError, setConfirmError] = useState<string | undefined>()
  const [error, setError] = useState<string | null>(null)
  const [info, setInfo] = useState<string | null>((useLocation().state as { notice?: string } | null)?.notice ?? null)     // the login sends an admin whose password has expired here (legacy: Admin/ResetPassword.aspx)
  const [busy, setBusy] = useState(false)
  // Each step replaces the form: focus moves to the heading of the new step, not to the top of the page.
  const heading = useRef<HTMLHeadingElement>(null)
  const lastStep = useRef(step.n)
  useEffect(() => {
    if (lastStep.current !== step.n) { lastStep.current = step.n; heading.current?.focus() }
  }, [step.n])

  async function run(fn: () => Promise<void>) {
    setError(null); setBusy(true)
    try { await fn() } catch (e) { setError(errorMessage(e)) } finally { setBusy(false) }
  }
  const restart = () => { setStep({ n: 'user' }); setError(null); setInfo(null); setCode(''); setChannel('') }

  const start = (e: React.FormEvent) => { e.preventDefault(); void run(async () => {
    const { data } = await publicApi.post<{ challengeId: string; channels: ChannelInfo[] }>(`${base}/forgot/start`, area === 'admin' ? { userName: userName.trim() } : { userNameOrEmail: userName.trim() })
    setStep({ n: 'choose', challengeId: data.challengeId, channels: data.channels })
  }) }

  const send = (e: React.FormEvent) => { e.preventDefault(); if (step.n !== 'choose') return
    if (!channel) return setError('Please choose Email or Mobile to receive the security code.')
    void run(async () => {
      await publicApi.post(`${base}/forgot/send`, { challengeId: step.challengeId, channel })
      setInfo(`A security code has been sent by ${channel}.`)
      setStep({ n: 'code', challengeId: step.challengeId, channel })
    }) }

  const verify = (e: React.FormEvent) => { e.preventDefault(); if (step.n !== 'code') return
    if (!code.trim()) return setError('Enter the security code you received.')
    void run(async () => {
      const { data } = await publicApi.post<{ resetRequestId: string }>(`${base}/forgot/verify`, { challengeId: step.challengeId, code: code.trim() })
      setInfo(null)
      setStep({ n: 'reset', resetRequestId: data.resetRequestId })
    }) }

  const reset = (e: React.FormEvent) => { e.preventDefault(); if (step.n !== 'reset') return
    const pwBad = !passwordRules.every(([, t]) => t(pw))
    const confirmBad = pw !== confirm
    setPwError(pwBad ? RULES_TEXT : undefined)
    setConfirmError(confirmBad ? 'The confirmation must match the new password exactly.' : undefined)
    if (pwBad || confirmBad) {
      const count = Number(pwBad) + Number(confirmBad)
      setError(`Please correct ${count} ${count === 1 ? 'field' : 'fields'} below.`)
      document.getElementById(pwBad ? 'p' : 'p2')?.focus()
      return
    }
    void run(async () => {
      await publicApi.post(`${base}/reset-password`, { resetRequestId: step.resetRequestId, newPassword: pw, confirmPassword: confirm })
      navigate(loginPath, { replace: true, state: { notice: 'Your password has been changed. Please sign in.' } })
    }) }

  return (
    <div className="card mx-auto max-w-md p-8 md:p-10">
      <h1 ref={heading} tabIndex={-1} className="mb-5 text-center text-2xl font-bold text-ink focus:outline-none">{step.n === 'reset' ? 'Change Your Password' : 'Recover Password'}</h1>
      {error && <div className="alert-danger mb-4" role="alert">{error}</div>}
      {info && !error && <div className="alert-info mb-4" role="status">{info}</div>}

      {step.n === 'user' && (
        <form onSubmit={start}>
          <Field label={area === 'admin' ? 'User Name' : 'User Name or Email'} htmlFor="u"><input placeholder={area === 'admin' ? 'User Name' : 'User Name or Email'} id="u" className="form-control" autoComplete="username" autoFocus value={userName} onChange={(e) => setUserName(e.target.value)} /></Field>
          <button aria-busy={busy || undefined} className="btn-brand w-full uppercase" disabled={busy || !userName.trim()}><BusyLabel busy={busy}>Next</BusyLabel></button>
        </form>
      )}

      {step.n === 'choose' && (
        <form onSubmit={send}>
          <fieldset className="mb-3">
            <legend className="mb-3 text-sm text-ink">How do you like to get security code?</legend>
            {step.channels.map((c) => (
              <label key={c.channel} className={`mb-2 flex items-center gap-2 text-sm ${c.available ? 'text-ink' : 'text-red-600 dark:text-red-400'}`}>
                <input type="radio" name="channel" disabled={!c.available} checked={channel === c.channel} onChange={() => setChannel(c.channel)} />
                {c.channel}{c.masked ? ` — ${c.masked}` : ''}
                {!c.available && (c.channel === 'Mobile' ? ' (Your mobile number is not available, please contact your HR.)' : ' (not available)')}
              </label>
            ))}
          </fieldset>
          <button aria-busy={busy || undefined} className="btn-brand mt-4 w-full uppercase" disabled={busy}><BusyLabel busy={busy}>Next</BusyLabel></button>
        </form>
      )}

      {step.n === 'code' && (
        <form onSubmit={verify}>
          <Field label="Verification Code" htmlFor="c"><input placeholder="Verification Code" id="c" className="form-control" maxLength={10} autoComplete="one-time-code" value={code} onChange={(e) => setCode(e.target.value)} /></Field>
          <button aria-busy={busy || undefined} className="btn-brand w-full uppercase" disabled={busy || !code.trim()}><BusyLabel busy={busy}>Next</BusyLabel></button>
        </form>
      )}

      {step.n === 'reset' && (
        <form onSubmit={reset} noValidate>
          <p className="mb-4 text-sm text-muted">Your password cannot be the same as your username. Use 8–15 characters with one lower case letter, one upper case letter, one digit and one special character (@ # $ % ^ + =).</p>
          <Field label="New Password" htmlFor="p" error={pwError}>
            <PasswordInput placeholder="New Password" id="p" maxLength={15} autoComplete="new-password" aria-describedby="p-rules" value={pw} onChange={(e) => { setPw(e.target.value); setPwError(undefined) }} />
            <PasswordChecklist id="p-rules" value={pw} />
          </Field>
          <Field label="Repeat Password" htmlFor="p2" error={confirmError}>
            <PasswordInput placeholder="Confirm Password" id="p2" maxLength={15} autoComplete="new-password" value={confirm} onChange={(e) => { setConfirm(e.target.value); setConfirmError(undefined) }} />
          </Field>
          <button aria-busy={busy || undefined} className="btn-brand w-full" disabled={busy || !pw || !confirm}><BusyLabel busy={busy}>Change Password</BusyLabel></button>
        </form>
      )}

      <div className="mt-4 text-center text-sm">
        {step.n !== 'user' ? <button type="button" className="btn-cancel" onClick={restart}><i className="bi bi-x-circle" aria-hidden="true" /> Cancel</button> : <Link to={loginPath} className="text-brand-ink underline hover:no-underline">Back to sign in</Link>}
      </div>
    </div>
  )
}
