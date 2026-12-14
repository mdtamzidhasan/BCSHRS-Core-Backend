import { useEffect, useState } from 'react'
import { ConfirmDialog } from '@/components/admin'
import { logout, refreshToken } from '@/lib/api'
import { authStore } from '@/store/auth'
import type { Area } from '@/lib/types'

/** The warning appears this long before the sign-in ends. */
const WARN_SECONDS = 120

/**
 * WCAG 2.2.1 (Timing Adjustable): the sign-in has a time limit (the legacy 20 / 40-minute session), so the user is told two minutes before it ends
 * and can stay signed in with one key press. "Stay signed in" asks the API for a new token pair (the same call the app makes on its own when the
 * short token expires); "Sign out" ends the session. When the time is up the session is cleared and the protected route sends the user to the login.
 */
export default function SessionTimeout({ area }: { area: Area }) {
  const store = authStore(area)
  const expiresAt = store((s) => s.sessionExpiresAt)
  const [now, setNow] = useState(() => Date.now())
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    if (!expiresAt) return
    const id = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(id)
  }, [expiresAt])

  const left = expiresAt ? Math.ceil((expiresAt - now) / 1000) : null

  useEffect(() => {
    if (left !== null && left <= 0) store.getState().expire()
  }, [left, store])

  if (left === null || left > WARN_SECONDS || left <= 0) return null

  const text = `${Math.floor(left / 60)}:${String(left % 60).padStart(2, '0')}`
  return (
    <ConfirmDialog
      title="Your session is about to end"
      message={`For your security you will be signed out in ${text}. Do you want to stay signed in?`}
      confirmLabel="Stay signed in" cancelLabel="Sign out" tone="brand" closeOnEscape={false} busy={busy}
      onConfirm={async () => { setBusy(true); try { await refreshToken(area) } finally { setBusy(false) } }}
      onCancel={() => void logout(area)}
    />
  )
}
