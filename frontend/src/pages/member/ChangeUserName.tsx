import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useMutation } from '@tanstack/react-query'
import { memberApi, errorMessage } from '@/lib/api'
import { PageHeader } from '@/components/admin'
import { BusyLabel } from '@/components/ui'

/**
 * LEGACY: Member/ChangeUserName.aspx. "From this page you can change your username. To do so, simply enter your new username in the TextBox below. Space will be trimed .". The text box (120 characters)
 * asks the sign-up page's name check while the member types and shows "User Name Availabe" with a tick or a cross; the button stays disabled until the name is free. A failed change says "Try again..".
 */
export default function ChangeUserName() {
  const [name, setName] = useState('')
  const [available, setAvailable] = useState(false)
  const [problem, setProblem] = useState('')
  const [fieldError, setFieldError] = useState<string | undefined>()
  const [done, setDone] = useState('')
  const successHeading = useRef<HTMLHeadingElement>(null)
  const input = useRef<HTMLInputElement>(null)

  // the name check of the legacy page (it ran on every key press; here after a short pause)
  useEffect(() => {
    const trimmed = name.trim()
    if (!trimmed) { setAvailable(false); return }
    let cancelled = false
    const t = setTimeout(() => {
      memberApi.get<{ available: boolean }>('/api/member/profile/username-available', { params: { name: trimmed } })
        .then((r) => { if (!cancelled) setAvailable(r.data.available) })
        .catch(() => { if (!cancelled) setAvailable(false) })
    }, 300)
    return () => { cancelled = true; clearTimeout(t) }
  }, [name])

  const change = useMutation({
    mutationFn: async () => (await memberApi.put<{ message: string }>('/api/member/profile/username', { userName: name.trim() })).data,
    onSuccess: (d) => { setDone(d.message); setProblem('') },
    onError: (e) => { setDone(''); setProblem(errorMessage(e)) },
  })

  // The success view replaces the form: focus its heading.
  useEffect(() => { if (done) successHeading.current?.focus() }, [done])

  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (!name.trim()) {
      setFieldError('Enter the new user name. Spaces at the start and the end are removed.')
      setProblem('Please enter a new user name.')
      input.current?.focus()
      return
    }
    if (!available) {
      setFieldError('This user name is not available. Choose another user name.')
      setProblem('Please choose an available user name.')
      input.current?.focus()
      return
    }
    setFieldError(undefined)
    change.mutate()
  }

  if (done) {
    return (
      <div>
        <PageHeader title="Change Username" subtitle="BCSHRS" />
        <div className="alert-success max-w-xl" role="status">
          <h2 ref={successHeading} tabIndex={-1} className="font-semibold focus:outline-none">Success</h2>
          <p>{done} Use the new user name the next time you sign in.</p>
        </div>
      </div>
    )
  }

  return (
    <div>
      <PageHeader title="Change Username" subtitle="BCSHRS" />
      <form noValidate onSubmit={submit} className="card max-w-xl space-y-3 p-4">
        <p className="text-ink">From this page you can change your username. To do so, simply enter your new username in the TextBox below. Space will be trimed .</p>
        <div role="alert">{problem && <div className="alert-danger">{problem}</div>}</div>
        <div>
          <label htmlFor="new-username" className="form-label">New User Name</label>
          <input
            ref={input}
            id="new-username"
            className="form-control"
            maxLength={120}
            autoComplete="username"
            placeholder="New User Name"
            aria-invalid={fieldError ? true : undefined}
            aria-describedby={fieldError ? 'uname-status uname-error' : 'uname-status'}
            value={name}
            onChange={(e) => { setName(e.target.value); setProblem(''); setFieldError(undefined) }}
          />
          {fieldError && <p id="uname-error" className="field-error">{fieldError}</p>}
        </div>
        <p id="uname-status" role="status" className={available ? 'text-green-700 dark:text-green-400' : 'text-red-600 dark:text-red-400'}>
          <i className={`bi ${available ? 'bi-check-circle' : 'bi-x-circle'}`} aria-hidden="true" /> {available ? 'User Name Availabe' : 'User Name not available'}
        </p>
        <button aria-busy={change.isPending || undefined} type="submit" className="btn-brand" disabled={change.isPending}><BusyLabel busy={change.isPending}>{'Change My Username'}</BusyLabel></button>
      </form>
    </div>
  )
}
