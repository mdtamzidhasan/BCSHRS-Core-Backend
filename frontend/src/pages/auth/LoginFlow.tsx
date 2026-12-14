import { useEffect, useRef, useState } from 'react'
import { useForm, type Resolver } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { completeLogin, authPath, errorMessage, publicApi } from '@/lib/api'
import { LoginStatus, statusOf, type Area, type ChannelInfo, type LoginResult, type TokenResult } from '@/lib/types'
import { BrandLogo, Field, PasswordInput, BusyLabel } from '@/components/ui'

/**
 * The login of both areas — LEGACY: Default.aspx / admin/Default.aspx + VerifyUser.aspx.
 *   1. credentials  -> POST {auth}/login        (member: user name + password; admin: company code + user name + password)
 *   2. channel      -> POST {auth}/otp/send     (Email / Mobile) — when the API answers OtpRequired
 *   3. code         -> POST {auth}/otp/verify   -> tokens -> /me
 * The admin API answers Authenticated (tokens at once) when the admin already passed the OTP today.
 */

const memberSchema = z.object({
  userName: z.string().trim().min(1, 'User name is required.').max(120),
  password: z.string().min(1, 'Password is required.').max(256),
})
const adminSchema = memberSchema.extend({
  companyCode: z.string().trim().min(1, 'Company code is required.').max(50),
})
type Values = z.infer<typeof adminSchema>

type Step =
  | { name: 'credentials' }
  | { name: 'channel'; challengeId: string; channels: ChannelInfo[] }
  | { name: 'code'; challengeId: string; channel: string }

/** `embedded`: only the form panel, in a card, for the landing page (its headings one level lower, below the page's h1). */
export default function LoginFlow({ area, embedded = false }: { area: Area; embedded?: boolean }) {
  const navigate = useNavigate()
  const location = useLocation()
  const [step, setStep] = useState<Step>({ name: 'credentials' })
  const [error, setError] = useState<string | null>(null)
  const [info, setInfo] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [code, setCode] = useState('')

  const base = authPath(area)
  const isAdmin = area === 'admin'
  const home = isAdmin ? '/admin/home' : '/member/dashboard'
  const from = (location.state as { from?: string } | null)?.from
  const notice = (location.state as { notice?: string } | null)?.notice

  const form = useForm<Values>({ resolver: zodResolver(isAdmin ? adminSchema : memberSchema) as unknown as Resolver<Values>, defaultValues: { companyCode: '', userName: '', password: '' } })

  // Each step replaces the form: focus moves to the heading of the new step (not to the top of the page). The first render is skipped.
  const stepHeading = useRef<HTMLHeadingElement>(null)
  const lastStep = useRef(step.name)
  useEffect(() => {
    if (lastStep.current !== step.name) { lastStep.current = step.name; stepHeading.current?.focus() }
  }, [step.name])

  async function finish(tokens: TokenResult) {
    await completeLogin(area, tokens)
    navigate(from && from.startsWith(isAdmin ? '/admin' : '/member') ? from : home, { replace: true })
  }

  async function onLogin(v: Values) {
    setError(null); setInfo(null); setBusy(true)
    try {
      const body = isAdmin ? v : { userName: v.userName, password: v.password }
      // 401 carries a LoginResult with the message, so accept it as a normal answer.
      const { data } = await publicApi.post<LoginResult>(`${base}/login`, body, { validateStatus: (s) => s === 200 || s === 401 })
      const status = statusOf(data.status)

      if (status === 'Authenticated' && data.tokens) return await finish(data.tokens)
      if (status === 'OtpRequired' && data.challengeId) {
        return setStep({ name: 'channel', challengeId: data.challengeId, channels: data.channels ?? [] })
      }
      if (status === 'PasswordExpired') {
        if (data.resetRequestId) return navigate('/reset-password', { state: { resetRequestId: data.resetRequestId } })
        // legacy admin/Default.aspx: an expired desktop password goes to Admin/ResetPassword.aspx, the recover-password wizard
        if (isAdmin) return navigate('/admin/forgot-password', { state: { notice: data.message || 'Your password has expired. Please set a new password.' } })
        return setError(data.message || 'Your password has expired. Please contact your administrator.')
      }
      setError(data.message || 'Login failed.')
    } catch (e) {
      setError(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }

  async function sendCode(challengeId: string, channel: string) {
    setError(null); setBusy(true)
    try {
      await publicApi.post(`${base}/otp/send`, { challengeId, channel })
      setCode('')
      setInfo(`A verification code has been sent by ${channel}.`)
      setStep({ name: 'code', challengeId, channel })
    } catch (e) {
      setError(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }

  async function verify(challengeId: string) {
    setError(null); setBusy(true)
    try {
      const { data } = await publicApi.post<TokenResult>(`${base}/otp/verify`, { challengeId, code: code.trim() })
      await finish(data)
    } catch (e) {
      setError(errorMessage(e))
      setBusy(false)
    }
  }

  const Title = embedded ? 'h2' : 'h1'
  const StepTitle = embedded ? 'h3' : 'h2'

  const panel = (
        <div className={embedded ? 'p-6 sm:p-8' : 'p-8 md:p-10'}>
          <Title ref={step.name === 'credentials' ? stepHeading : undefined} tabIndex={-1} className="mb-6 text-2xl font-bold text-ink focus:outline-none">{isAdmin ? 'Admin Sign In' : embedded ? 'Member Sign In' : 'Welcome Back'}</Title>

          {notice && step.name === 'credentials' && !error && <div className="alert-success mb-4" role="status">{notice}</div>}
          {error && (
            <div className="alert-danger mb-4" role="alert">
              {error}
              {/* legacy Default.aspx: the not-approved and locked-out texts end with a "Help?" link to QuickContact.aspx (a new tab) */}
              {!isAdmin && /^Your account has (not yet been approved|been locked out)/.test(error) && <> <Link to="/quick-contact" target="_blank" className="font-bold underline">Help?<span className="sr-only"> (opens in a new tab)</span></Link></>}
            </div>
          )}
          {info && !error && <div className="alert-success mb-4" role="status">{info}</div>}

          {step.name === 'credentials' && (
            <form onSubmit={form.handleSubmit(onLogin)} noValidate>
              {isAdmin && (
                <Field label="Company Code" htmlFor="companyCode" announce error={form.formState.errors.companyCode?.message}>
                  <input placeholder="Company Code" id="companyCode" className="form-control" {...form.register('companyCode')} />
                </Field>
              )}
              <Field label="Username" htmlFor="userName" announce error={form.formState.errors.userName?.message}>
                <input placeholder="User Name" id="userName" className="form-control" autoComplete="username" {...form.register('userName')} />
              </Field>
              <Field label="Password" htmlFor="password" announce error={form.formState.errors.password?.message}>
                <PasswordInput placeholder="Password" id="password" autoComplete="current-password" {...form.register('password')} />
              </Field>

              <div className="mb-5 text-sm">
                <Link to={isAdmin ? '/admin/forgot-password' : '/forgot-password'} className="text-brand-ink underline hover:no-underline">Forgot password?</Link>
              </div>

              <button aria-busy={busy || undefined} type="submit" className="btn-brand w-full" disabled={busy}><BusyLabel busy={busy}>{'Sign In'}</BusyLabel></button>

              <p className="mt-4 text-center text-sm text-muted">
                {isAdmin
                  ? <>Employee? <Link to="/login" className="text-brand-ink underline hover:no-underline">Member sign in</Link></>
                  : <>New here? <Link to="/register" className="text-brand-ink underline hover:no-underline">Create an account</Link></>}
              </p>
            </form>
          )}

          {step.name === 'channel' && (
            <div>
              <StepTitle ref={stepHeading} tabIndex={-1} className="mb-2 text-xl font-bold text-ink focus:outline-none">Send a verification code</StepTitle>
              <p className="mb-4 text-sm text-muted">Where should we send your verification code?</p>
              <div className="space-y-2">
                {step.channels.map((c) => (
                  <button key={c.channel} type="button" disabled={!c.available || busy} onClick={() => sendCode(step.challengeId, c.channel)}
                    className="btn-outline w-full justify-start">
                    <i className={`bi ${c.channel === 'Email' ? 'bi-envelope' : 'bi-phone'}`} aria-hidden="true" />
                    {c.channel}{c.masked ? ` — ${c.masked}` : ''}{!c.available && ' (not available)'}
                  </button>
                ))}
                {step.channels.length === 0 && <p className="alert-danger" role="alert">No verification channel is available for this account.</p>}
              </div>
              <button type="button" className="mt-4 text-sm text-brand-ink underline hover:no-underline" onClick={() => { setStep({ name: 'credentials' }); setError(null) }}>
                ← Back to sign in
              </button>
            </div>
          )}

          {step.name === 'code' && (
            <form onSubmit={(e) => { e.preventDefault(); void verify(step.challengeId) }}>
              <StepTitle ref={stepHeading} tabIndex={-1} className="mb-4 text-xl font-bold text-ink focus:outline-none">Enter the verification code</StepTitle>
              <Field label="Verification code" htmlFor="code">
                <input placeholder="Verification code" id="code" className="form-control tracking-[0.4em]" inputMode="numeric" maxLength={20} autoComplete="one-time-code"
                  value={code} onChange={(e) => setCode(e.target.value)} />
              </Field>
              <button aria-busy={busy || undefined} type="submit" className="btn-brand w-full" disabled={busy || !code.trim()}><BusyLabel busy={busy}>{'Verify'}</BusyLabel></button>
              <div className="mt-4 flex justify-between text-sm">
                <button type="button" className="text-brand-ink underline hover:no-underline" disabled={busy} onClick={() => sendCode(step.challengeId, step.channel)}>Resend code</button>
                <button type="button" className="btn-cancel" onClick={() => { setError(null); setInfo(null); setStep({ name: 'credentials' }) }}><i className="bi bi-x-circle" aria-hidden="true" /> Cancel</button>
              </div>
            </form>
          )}
        </div>
  )

  if (embedded) return <div className="card overflow-hidden">{panel}</div>

  return (
    <div className="mx-auto max-w-5xl">
      <div className="card grid overflow-hidden md:grid-cols-2">
        <div className="hidden flex-col justify-center gap-4 bg-linear-to-br from-[#eef1ff] to-[#f7f5ff] p-10 text-brand-dark md:flex dark:from-[#1b1f3a] dark:to-[#161a30] dark:text-[#b8b6ff]">
          <BrandLogo />
          <p className="text-black dark:text-white">
            HR / Payroll / Tax — includes all payroll processes and supports HR &amp; tax assessment related statements that the employers / employees need.
          </p>
          <p className="flex items-center gap-2 text-sm text-black dark:text-white"><i className="bi bi-lock-fill" aria-hidden="true" /> Secured connection — your IP is logged</p>
        </div>

        {panel}
      </div>
    </div>
  )
}

export { LoginStatus }
