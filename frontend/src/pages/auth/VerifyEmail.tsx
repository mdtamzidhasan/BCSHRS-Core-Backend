import { useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { errorMessage, publicApi } from '@/lib/api'
import { Spinner } from '@/components/ui'

// Landing page of the e-mail verification link: /verify-email?userId=...&token=... -> GET /api/auth/verify-email.
export default function VerifyEmail() {
  const [params] = useSearchParams()
  const userId = params.get('userId')
  const token = params.get('token')
  const [state, setState] = useState<{ ok: boolean; message: string } | null>(userId && token ? null : { ok: false, message: 'This verification link is not valid.' })

  useEffect(() => {
    if (!userId || !token) return
    let cancelled = false
    publicApi.get<{ message: string }>('/api/auth/verify-email', { params: { userId, token } })
      .then((r) => !cancelled && setState({ ok: true, message: r.data.message }))
      .catch((e) => !cancelled && setState({ ok: false, message: errorMessage(e) }))
    return () => { cancelled = true }
  }, [userId, token])

  return (
    <div className="card mx-auto max-w-md p-8 text-center">
      {/* WCAG 4.1.3 / 2.4.6: the waiting state is a status with a page heading (the title follows the heading) */}
      {!state ? <><h1 className="sr-only">Verify e-mail</h1><div role="status" className="flex items-center justify-center gap-2 text-muted"><Spinner /> Verifying your account…</div></> : (
        <>
          <i className={`bi ${state.ok ? 'bi-patch-check text-green-700 dark:text-green-400' : 'bi-x-octagon text-red-600 dark:text-red-400'} text-5xl`} aria-hidden />
          <h1 className="mt-3 mb-2 text-xl font-bold text-ink">{state.ok ? 'Account verified' : 'Verification failed'}</h1>
          <p className="mb-6 text-sm text-muted">{state.message}</p>
          <Link to="/login" className="btn-brand">Go to sign in</Link>
        </>
      )}
    </div>
  )
}
