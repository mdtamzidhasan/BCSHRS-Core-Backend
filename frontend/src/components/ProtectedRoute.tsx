import { useEffect } from 'react'
import { Navigate, Outlet, useLocation } from 'react-router-dom'
import { PageLoader } from './ui'
import { bootSession } from '@/lib/api'
import { useAuth } from '@/store/auth'
import type { Area } from '@/lib/types'

/** Guards a whole area. After a reload it restores the session (refresh token -> /me) before deciding. */
export default function ProtectedRoute({ area }: { area: Area }) {
  const { user, booting, timedOut, notice } = useAuth(area)
  const location = useLocation()

  useEffect(() => {
    if (!user) void bootSession(area)
  }, [area, user])

  if (booting) return <PageLoader />
  if (!user) return <Navigate to={area === 'admin' ? '/admin/login' : '/login'} replace state={{ from: location.pathname, ...(timedOut ? { notice: 'Your session has ended because of the time limit. Please sign in again.' } : notice ? { notice } : {}) }} />
  return <Outlet />
}
