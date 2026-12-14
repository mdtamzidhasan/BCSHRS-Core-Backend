import { useCallback, useEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { errorMessage, publicApi } from '@/lib/api'
import type { Captcha } from '@/lib/types'
import { Field, PasswordInput, BusyLabel } from '@/components/ui'

// LEGACY: the password rules of register.js (8-15 chars, upper, lower, digit, one of @#$%^+=).
export const passwordRules: [string, (v: string) => boolean][] = [
  ['At least 8 characters', (v) => v.length >= 8],
  ['One uppercase letter', (v) => /[A-Z]/.test(v)],
  ['One lowercase letter', (v) => /[a-z]/.test(v)],
  ['One digit', (v) => /[0-9]/.test(v)],
  ['One special character (@#$%^+=)', (v) => /[@#$%^+=]/.test(v)],
]

/** The rules with a met / not met state. Colour and icon are not the only signal: the text says it too (WCAG 1.4.1). */
export function PasswordChecklist({ value, id }: { value: string; id?: string }) {
  // No aria-live here: the list changes on every key press, so it is not announced each time. `id`: the password input names it in aria-describedby (WCAG 1.3.1 / 3.3.2), so the rules are read on focus.
  return (
    <ul id={id} className="mt-2 space-y-0.5 text-xs">
      {passwordRules.map(([label, test]) => {
        const ok = test(value)
        return (
          <li key={label} className={ok ? 'text-green-700 dark:text-green-400' : 'text-red-600 dark:text-red-400'}>
            <i className={`bi ${ok ? 'bi-check-circle-fill' : 'bi-x-circle-fill'}`} aria-hidden="true" /> {label}
            <span className="sr-only"> ({ok ? 'met' : 'not met'})</span>
          </li>
        )
      })}
    </ul>
  )
}

/**
 * Math captcha. The question is the description of the answer field (a screen reader reads it when the field gets focus).
 * A refresh or a failed load is announced through the status region and shown on the screen.
 * `reloadKey`: a page that has used the challenge (a captcha is single-use) changes it to get a new one.
 * `error`: the field error (aria-invalid + aria-describedby on the answer field).
 */
export function CaptchaBox({ value, onChange, onChallenge, reloadKey = 0, error }: { value: string; onChange: (v: string) => void; onChallenge: (id: string) => void; reloadKey?: number; error?: string }) {
  const [captcha, setCaptcha] = useState<Captcha | null>(null)
  const [status, setStatus] = useState('')
  const [failed, setFailed] = useState(false)
  const load = useCallback(async (announce = true) => {
    try {
      const { data } = await publicApi.get<Captcha>('/api/auth/register/captcha')
      setCaptcha(data)
      setFailed(false)
      onChallenge(data.challengeId)
      onChange('')
      setStatus(announce ? 'A new security check is ready. Type the answer to the question.' : '')
    } catch {
      setCaptcha(null)
      setFailed(true)
      setStatus('The security check could not be loaded. Press the refresh button to try again.')
    }
  }, [onChallenge, onChange])
  useEffect(() => { void load(reloadKey > 0) }, [load, reloadKey])

  const describedBy = ['captcha-question', 'captcha-status', error ? 'captcha-error' : ''].filter(Boolean).join(' ')
  return (
    <div>
      <label className="form-label" htmlFor="captcha">Security Check</label>
      <div className="mb-2 flex items-center gap-2">
        <span id="captcha-question" className="rounded-lg bg-surface-2 px-3 py-2 font-bold text-ink">{captcha ? `${captcha.question}` : 'No question yet'}</span>
        <button type="button" onClick={() => void load()} className="btn-report px-3" aria-label="Refresh security check"><i className="bi bi-arrow-repeat" aria-hidden="true" /></button>
      </div>
      <p id="captcha-status" role="status" className={failed ? 'mb-2 text-sm text-red-700 dark:text-red-400' : 'sr-only'}>{status}</p>
      <input
        id="captcha"
        type="number"
        inputMode="numeric"
        className="form-control"
        placeholder="Your answer"
        value={value}
        onChange={(e) => onChange(e.target.value)}
        aria-required="true"
        aria-invalid={error ? true : undefined}
        aria-describedby={describedBy}
      />
      {error && <p id="captcha-error" className="field-error">{error}</p>}
    </div>
  )
}

type Form = { userName: string; email: string; employeeId: string; companyCode: string; password: string; confirmPassword: string; captchaAnswer: string; accept: boolean }
type Errors = Partial<Record<keyof Form, string>>
const FIELD_ORDER: (keyof Form)[] = ['userName', 'email', 'employeeId', 'companyCode', 'password', 'confirmPassword', 'captchaAnswer', 'accept']
const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/

export default function Register() {
  const [f, setF] = useState<Form>({ userName: '', email: '', employeeId: '', companyCode: '', password: '', confirmPassword: '', captchaAnswer: '', accept: false })
  const [challengeId, setChallengeId] = useState('')
  const [showRules, setShowRules] = useState(false)
  const [errors, setErrors] = useState<Errors>({})
  const [error, setError] = useState<string | null>(null)
  const [done, setDone] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [captchaReload, setCaptchaReload] = useState(0)
  const doneHeading = useRef<HTMLHeadingElement>(null)
  const set = (k: keyof Form) => (e: React.ChangeEvent<HTMLInputElement>) => setF((p) => ({ ...p, [k]: e.target.type === 'checkbox' ? e.target.checked : e.target.value }))
  const setCaptchaAnswer = useCallback((v: string) => setF((p) => ({ ...p, captchaAnswer: v })), [])

  // The success view replaces the form: move focus to its heading, so the keyboard user does not fall back to the top of the page.
  useEffect(() => { if (done) doneHeading.current?.focus() }, [done])

  function validate(): Errors {
    const e: Errors = {}
    if (!f.userName.trim()) e.userName = 'User name is required.'
    if (!f.email.trim()) e.email = 'Email address is required.'
    else if (!EMAIL.test(f.email.trim())) e.email = 'Email address must look like name@example.com.'
    if (!f.employeeId.trim()) e.employeeId = 'Employee ID is required.'
    if (!f.companyCode.trim()) e.companyCode = 'Company code is required.'
    if (!f.password) e.password = 'Password is required.'
    else if (!passwordRules.every(([, t]) => t(f.password))) e.password = 'Password does not meet all the rules: 8 to 15 characters with an uppercase letter, a lowercase letter, a digit and one of @#$%^+=.'
    if (!f.confirmPassword) e.confirmPassword = 'Type the password again to confirm it.'
    else if (f.password !== f.confirmPassword) e.confirmPassword = 'The confirmation must match the password exactly.'
    if (!f.captchaAnswer.trim()) e.captchaAnswer = 'Type the answer to the security check.'
    if (!f.accept) e.accept = 'You must agree to the Terms and Conditions before you can register.'
    return e
  }

  async function submit(ev: React.FormEvent) {
    ev.preventDefault()
    setError(null)
    const errs = validate()
    setErrors(errs)
    const first = FIELD_ORDER.find((k) => errs[k])
    if (first) {
      const count = Object.keys(errs).length
      setError(`Please correct ${count} ${count === 1 ? 'field' : 'fields'} below.`)
      document.getElementById(first === 'accept' ? 'accept' : first === 'captchaAnswer' ? 'captcha' : first)?.focus()
      return
    }
    setBusy(true)
    try {
      const { data } = await publicApi.post<{ message: string }>('/api/auth/register', {
        userName: f.userName.trim(), employeeId: f.employeeId.trim(), companyCode: f.companyCode.trim(), email: f.email.trim(),
        password: f.password, confirmPassword: f.confirmPassword, captchaChallengeId: challengeId, captchaAnswer: f.captchaAnswer.trim(), acceptTerms: true,
      })
      setDone(data.message)
    } catch (err) {
      setError(errorMessage(err))
      setBusy(false)
      // the server checks the captcha first and a captcha is single use: a new question for the next try
      setF((p) => ({ ...p, captchaAnswer: '' }))
      setCaptchaReload((n) => n + 1)
    }
  }

  if (done) {
    return (
      <div className="card mx-auto max-w-lg p-8 text-center">
        <i className="bi bi-envelope-check text-5xl text-brand-ink" aria-hidden="true" />
        <h1 ref={doneHeading} tabIndex={-1} className="mt-3 mb-2 text-2xl font-bold text-ink focus:outline-none">Check your e-mail</h1>
        <p className="mb-6 text-muted">{done}</p>
        <Link to="/login" className="btn-brand">Go to sign in</Link>
      </div>
    )
  }

  return (
    <form onSubmit={submit} className="card mx-auto max-w-3xl p-8 md:p-10" noValidate>
      <h1 className="mb-4 text-2xl font-bold text-ink">Create a new account</h1>
      <hr className="mb-5 border-line-soft" />
      <div role="alert">{error && <div className="alert-danger mb-4">{error}</div>}</div>

      <div className="grid gap-x-5 md:grid-cols-2">
        <Field label="User Name" htmlFor="userName" error={errors.userName}><input placeholder="User Name" id="userName" className="form-control" maxLength={120} autoComplete="username" value={f.userName} onChange={set('userName')} /></Field>
        <Field label="Email Address" htmlFor="email" error={errors.email}><input placeholder="Email Address" id="email" type="email" className="form-control" maxLength={100} autoComplete="email" value={f.email} onChange={set('email')} /></Field>
        <Field label="Employee ID" htmlFor="employeeId" error={errors.employeeId}><input placeholder="Employee ID" id="employeeId" className="form-control" maxLength={20} value={f.employeeId} onChange={set('employeeId')} /></Field>
        <Field label="Company Code" htmlFor="companyCode" error={errors.companyCode}><input placeholder="Company Code" id="companyCode" className="form-control" maxLength={20} value={f.companyCode} onChange={set('companyCode')} /></Field>
        <Field label="Password" htmlFor="password" error={errors.password}>
          <PasswordInput placeholder="Password" id="password" maxLength={15} autoComplete="new-password" value={f.password} onChange={set('password')} onFocus={() => setShowRules(true)} aria-describedby={showRules ? 'password-rules' : undefined} />
          {showRules && <PasswordChecklist id="password-rules" value={f.password} />}
        </Field>
        <Field label="Confirm Password" htmlFor="confirmPassword" error={errors.confirmPassword}>
          <PasswordInput placeholder="Confirm Password" id="confirmPassword" maxLength={15} autoComplete="new-password" value={f.confirmPassword} onChange={set('confirmPassword')} />
        </Field>
        <div className="mb-4"><CaptchaBox value={f.captchaAnswer} onChange={setCaptchaAnswer} onChallenge={setChallengeId} reloadKey={captchaReload} error={errors.captchaAnswer} /></div>
        <div className="mb-4 pt-7">
          <label className="flex items-start gap-2 text-sm text-ink">
            <input id="accept" type="checkbox" className="mt-1" checked={f.accept} onChange={set('accept')} aria-invalid={errors.accept ? true : undefined} aria-describedby={errors.accept ? 'accept-error' : undefined} />
            <span>Agree our <Link to="/terms-and-use" target="_blank" className="text-brand-ink underline hover:no-underline">Terms and Conditions<span className="sr-only"> (opens in a new tab)</span></Link></span>
          </label>
          {errors.accept && <p id="accept-error" className="field-error">{errors.accept}</p>}
        </div>
        <p className="mb-4 text-sm"><Link to="/reason-of-share" target="_blank" className="text-brand-ink underline hover:no-underline">Why i will share this information?<span className="sr-only"> (opens in a new tab)</span></Link></p>
      </div>

      <button aria-busy={busy || undefined} type="submit" className="btn-brand mt-2 w-full" disabled={busy}><BusyLabel busy={busy}>Create Account</BusyLabel></button>
      <p className="mt-4 text-center text-sm text-muted">Already have an account? <Link to="/login" className="text-brand-ink underline hover:no-underline">Login</Link></p>
    </form>
  )
}
