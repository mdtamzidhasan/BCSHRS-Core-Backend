import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { memberApi, errorMessage } from '@/lib/api'
import { PageHeader } from '@/components/admin'
import { BusyLabel, Field } from '@/components/ui'

/** The mobile rule of the legacy page (the server runs the same one). */
const MOBILE = /^(?:\+88|01)?(?:\d{11}|\d{13})$/
const MOBILE_RULE = 'Mobile number is not valid. Enter 11 digits, for example 01712345678, or +88 followed by the number.'

/**
 * LEGACY: Member/AddMobileNo.aspx. "From this page add your bangladeshi mobile no. To do so, simply enter your mobile no in the TextBox below."; when the employee already has a number that matches
 * the rule the page adds "Your current mobile number is ... .You can update your mobile no.". The number is saved on the employee record of the company; a wrong number says "Invalid mobile number.".
 */
export default function AddMobile() {
  const [mobile, setMobile] = useState('')
  const [problem, setProblem] = useState('')
  const [fieldError, setFieldError] = useState<string | undefined>()
  const [done, setDone] = useState('')
  const successHeading = useRef<HTMLHeadingElement>(null)
  const input = useRef<HTMLInputElement>(null)

  const current = useQuery({
    queryKey: ['member-mobile'],
    queryFn: async () => (await memberApi.get<{ currentMobile: string | null }>('/api/member/profile/mobile')).data.currentMobile,
  })

  const save = useMutation({
    mutationFn: async () => (await memberApi.put<{ message: string }>('/api/member/profile/mobile', { mobile })).data,
    onSuccess: (d) => { setDone(d.message); setProblem('') },
    onError: (e) => { setDone(''); setProblem(errorMessage(e)) },
  })

  // The success view replaces the form: focus its heading.
  useEffect(() => { if (done) successHeading.current?.focus() }, [done])

  const submit = (e: FormEvent) => {
    e.preventDefault()
    setDone('')
    if (!MOBILE.test(mobile)) {
      setFieldError(MOBILE_RULE)
      setProblem('Please correct the mobile number below.')
      input.current?.focus()
      return
    }
    setFieldError(undefined)
    setProblem('')
    save.mutate()
  }

  if (done) {
    return (
      <div>
        <PageHeader title="Add Mobile No." subtitle="BCSHRS" />
        <div className="alert-success max-w-xl" role="status">
          <h2 ref={successHeading} tabIndex={-1} className="font-semibold focus:outline-none">Success</h2>
          <p>{done}</p>
        </div>
      </div>
    )
  }

  return (
    <div>
      <PageHeader title="Add Mobile No." subtitle="BCSHRS" />
      <form noValidate onSubmit={submit} className="card max-w-xl space-y-3 p-4" aria-describedby="mobile-info">
        <p id="mobile-info" className="text-ink">
          {current.data
            ? `Your current mobile number is ${current.data}.You can update your mobile no.`
            : 'From this page  add your bangladeshi mobile no. To do so, simply enter your mobile no in the TextBox below.'}
        </p>
        <div role="alert">{problem && <div className="alert-danger">{problem}</div>}</div>
        <Field label="Mobile number" htmlFor="mobile-number" error={fieldError}>
          <input ref={input} id="mobile-number" className="form-control" type="tel" inputMode="tel" autoComplete="tel" placeholder="Mobile number" value={mobile} onChange={(e) => { setMobile(e.target.value); setFieldError(undefined) }} />
        </Field>
        <button aria-busy={save.isPending || undefined} type="submit" className="btn-brand" disabled={save.isPending}><BusyLabel busy={save.isPending}>{'Add Mobile Number'}</BusyLabel></button>
      </form>
    </div>
  )
}
