import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import { publicApi, errorMessage } from '@/lib/api'
import { CaptchaBox } from '@/pages/auth/Register'
import { BusyLabel, Field } from '@/components/ui'

/** The page's own validators (RegularExpressionValidator), with their texts. */
const COMMENT = /^[a-zA-Z0-9_ .]*$/
const PHONE = /^\d{11}$/

/**
 * LEGACY: QuickContact.aspx, the public "Help" page: a person who cannot get into the site gives the user name (or the e-mail address), a phone number and a short comment. The request is mailed to the admins
 * of the person's company who asked for such mails (the mail names the employee: code, name, e-mail address, designation, company, and the comment), saved, and the phone number gets a thank-you SMS. The legacy
 * captcha picture is the math captcha of the registration page.
 */
export default function QuickContact() {
  const [userName, setUserName] = useState('')
  const [phone, setPhone] = useState('')
  const [comment, setComment] = useState('')
  const [answer, setAnswer] = useState('')
  const [challenge, setChallenge] = useState('')
  const [reload, setReload] = useState(0)
  const [problem, setProblem] = useState('')
  const [errors, setErrors] = useState<{ userName?: string; phone?: string; comment?: string; answer?: string }>({})
  const [busy, setBusy] = useState(false)
  const [done, setDone] = useState('')
  const doneHeading = useRef<HTMLHeadingElement>(null)

  const onChallenge = useCallback((id: string) => setChallenge(id), [])
  // Stable identity: CaptchaBox reloads its challenge when this callback changes.
  const onAnswer = useCallback((v: string) => { setAnswer(v); setErrors((p) => ({ ...p, answer: undefined })) }, [])
  useEffect(() => { if (done) doneHeading.current?.focus() }, [done])

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    const next: typeof errors = {}
    if (!userName.trim()) next.userName = 'User name or email is required. Enter the user name or the e-mail address you use to sign in.'
    if (phone && !PHONE.test(phone)) next.phone = 'Mobile number should be 11 digits, for example 01712345678.'
    if (!COMMENT.test(comment)) next.comment = 'Comment is not valid: only letters, numbers, spaces, dots and underscores are allowed.'
    if (!answer.trim()) next.answer = 'Type the answer to the security check.'
    setErrors(next)
    const order: (keyof typeof next)[] = ['userName', 'phone', 'comment', 'answer']
    const first = order.find((k) => next[k])
    if (first) {
      const count = order.filter((k) => next[k]).length
      setProblem(`Please correct ${count} ${count === 1 ? 'field' : 'fields'} below.`)
      document.getElementById(first === 'answer' ? 'captcha' : first === 'userName' ? 'qc-user' : first === 'phone' ? 'qc-phone' : 'qc-comment')?.focus()
      return
    }
    setProblem('')
    setBusy(true)
    try {
      const { data } = await publicApi.post<{ message: string }>('/api/public/quick-contact', { userNameOrEmail: userName.trim(), phoneNumber: phone, comment, captchaChallengeId: challenge, captchaAnswer: answer.trim() })
      setDone(data.message)
    } catch (err) {
      setProblem(errorMessage(err))
      setReload((n) => n + 1)                                  // the captcha was used: a new one
    } finally { setBusy(false) }
  }

  if (done) {
    return (
      <div className="card mx-auto max-w-lg p-8 text-center">
        <i className="bi bi-check-circle text-5xl text-brand-ink" aria-hidden="true" />
        <h1 ref={doneHeading} tabIndex={-1} className="mt-3 mb-2 text-2xl font-bold text-ink focus:outline-none">Help</h1>
        <p role="status" className="text-ink">{done}</p>
      </div>
    )
  }

  return (
    <div className="mx-auto grid max-w-5xl gap-8 md:grid-cols-2">
      <section>
        <h1 className="mb-3 text-3xl font-bold text-ink">Help</h1>
        <p className="text-ink">
          For any sort of assistance regarding accessing the website please provide your valid information. Describe your difficulties in a short narration within 250 characters. Our response team will take necessary action within shortest time.
        </p>
      </section>
      <form onSubmit={submit} noValidate className="card space-y-4 p-6" aria-labelledby="quick-title">
        <h2 id="quick-title" className="text-xl font-semibold text-ink">Required Information</h2>
        <div role="alert">{problem && <div className="alert-danger">{problem}</div>}</div>
        {/* WCAG 3.3.2: say before the first submit which fields must be filled in (the labels keep the legacy words) */}
        <p className="text-sm text-muted">User Name or Email and the Security Check must be filled in. Phone Number is optional.</p>
        <Field label="User Name or Email" htmlFor="qc-user" error={errors.userName}>
          <input id="qc-user" aria-required="true" className="form-control" maxLength={120} autoComplete="username" placeholder="User Name or Email..." value={userName} onChange={(e) => { setUserName(e.target.value); setErrors((p) => ({ ...p, userName: undefined })) }} />
        </Field>
        <Field label="Phone Number" htmlFor="qc-phone" error={errors.phone}>
          <input id="qc-phone" className="form-control" type="tel" inputMode="numeric" maxLength={11} autoComplete="tel" placeholder="Phone Number..." value={phone} onChange={(e) => { setPhone(e.target.value); setErrors((p) => ({ ...p, phone: undefined })) }} />
        </Field>
        <Field label="Comment" htmlFor="qc-comment" error={errors.comment}>
          <textarea id="qc-comment" className="form-control" rows={4} maxLength={250} placeholder="Comment.." aria-describedby="qc-comment-help" value={comment} onChange={(e) => { setComment(e.target.value); setErrors((p) => ({ ...p, comment: undefined })) }} />
          <p id="qc-comment-help" className="mt-1 text-sm text-muted">Letters, numbers, spaces, dots and underscores; 250 characters at most.</p>
        </Field>
        <CaptchaBox value={answer} onChange={onAnswer} onChallenge={onChallenge} reloadKey={reload} error={errors.answer} />
        <button aria-busy={busy || undefined} type="submit" className="btn-brand" disabled={busy}><BusyLabel busy={busy}>{'Submit'}</BusyLabel></button>
      </form>
    </div>
  )
}
