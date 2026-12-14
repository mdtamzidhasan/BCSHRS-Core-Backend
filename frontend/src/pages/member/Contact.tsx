import { useEffect, useRef, useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { memberApi, errorMessage } from '@/lib/api'
import { PageHeader } from '@/components/admin'
import { BusyLabel } from '@/components/ui'

const MAX = 140
/** The legacy page refused ! @ # $ % ^ & * SPACE ( ) , ? " : { } | < > (a space in the class: only one-word texts passed); like Instant Message only the angle brackets are refused now. */
const SPECIAL = /[<>]/
/** A short version of the legacy "script" check (the server runs the full pattern and answers the same text). */
const LOOKS_LIKE_SCRIPT = /<\s*\/?\s*(script|iframe|object|embed|form|style|svg|img|link|meta|body|base|video|audio)|['"]\s*on\w+\s*=/i

/**
 * LEGACY: Member/contact.aspx "Contact Us" of the member dashboard: a Message box of 140 characters with the "N characters left" counter and a Send button (not usable until something is typed). The comment is
 * e-mailed to the HR Pack mailbox with the subject "Mail from {employee} of {company}"; the member's own e-mail address is the Reply-To, so HR answers with "Reply". The legacy page showed "Success" also when the
 * send had failed; here a failure shows its text.
 */
export default function MemberContact() {
  const [text, setText] = useState('')
  const [problem, setProblem] = useState('')
  const [fieldError, setFieldError] = useState<string | undefined>()
  const [sent, setSent] = useState(false)
  const successHeading = useRef<HTMLHeadingElement>(null)
  const field = useRef<HTMLTextAreaElement>(null)

  const send = useMutation({
    mutationFn: async () => (await memberApi.post<{ message: string }>('/api/member/contact', { message: text })).data,
    onSuccess: () => { setSent(true); setProblem(''); setText('') },
    onError: (e) => { setSent(false); setProblem(errorMessage(e)) },
  })

  // The success message appears below the form: move focus to its heading.
  useEffect(() => { if (sent) successHeading.current?.focus() }, [sent])

  const left = MAX - text.length
  const submit = () => {
    setSent(false)
    let rule: string | undefined
    if (!text.trim()) rule = 'Message is required. Write your message in the box.'
    else if (LOOKS_LIKE_SCRIPT.test(text)) rule = 'Message is not valid: script code and HTML tags are not allowed.'
    else if (SPECIAL.test(text)) rule = 'Message is not valid: the characters < and > are not allowed.'
    if (rule) {
      setFieldError(rule)
      setProblem('Your message was not sent. Please correct the message below.')
      field.current?.focus()
      return
    }
    setFieldError(undefined)
    setProblem('')
    send.mutate()
  }

  return (
    <div>
      <PageHeader title="Contact Us" subtitle="BCSHRS" />
      <form noValidate onSubmit={(e) => { e.preventDefault(); submit() }} className="card max-w-xl space-y-3 p-4">
        <div>
          <label htmlFor="contact-message" className="form-label">Message</label>
          <textarea
            ref={field}
            id="contact-message"
            className="form-control"
            rows={7}
            maxLength={MAX}
            placeholder="Message"
            aria-invalid={fieldError ? true : undefined}
            aria-describedby={fieldError ? 'contact-left contact-error' : 'contact-left'}
            value={text}
            onChange={(e) => { setText(e.target.value); setSent(false); setFieldError(undefined) }}
          />
          <p id="contact-left" className={`mt-1 text-sm ${left <= 0 ? 'font-semibold text-red-600 dark:text-red-400' : 'text-muted'}`}>{left <= 0 ? 'You have reached the limit' : `${left} characters left`}</p>
          {fieldError && <p id="contact-error" className="field-error" role="alert">{fieldError}</p>}
        </div>
        <button aria-busy={send.isPending || undefined} type="submit" className="btn-brand" disabled={send.isPending}><BusyLabel busy={send.isPending}>{'Send'}</BusyLabel></button>
      </form>

      {sent && (
        <div className="alert-success mt-4 max-w-xl" role="status">
          <h2 ref={successHeading} tabIndex={-1} className="font-semibold focus:outline-none">Success</h2>
          <p>Your comment has been successfuly sent.</p>
        </div>
      )}
      {problem && !sent && (
        <div className="alert-danger mt-4 max-w-xl" role="alert">
          <h2 className="font-semibold">Not sent</h2>
          <p>{problem}</p>
        </div>
      )}
    </div>
  )
}
