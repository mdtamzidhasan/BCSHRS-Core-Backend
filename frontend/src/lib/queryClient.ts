import { QueryClient } from '@tanstack/react-query'
import { useAdminAuth, useMemberAuth, type AuthState } from '@/store/auth'

/** The one React Query cache of the app (main.tsx hands it to QueryClientProvider). */
export const queryClient = new QueryClient({ defaultOptions: { queries: { retry: 1, refetchOnWindowFocus: false } } })

/**
 * Forget every cached server answer (payslip data, menus, lists ...). Query keys do not carry the user, so without this the next person who signs in
 * on the same tab would first be shown the answers of the one before (QA report FE-1: shared office PCs).
 */
export function forgetCachedData(): void {
  queryClient.clear()
}

const who = (s: AuthState) => (s.user ? `${s.user.companyCode ?? ''}|${s.user.userName}` : null)

// A sign-in that ends in any way (Logout, the time limit, a refresh the server refuses, a failed /me), or that another user's sign-in replaces,
// takes the cache with it. Both areas share the cache, so the other area simply loads its data again.
for (const store of [useMemberAuth, useAdminAuth]) {
  store.subscribe((now, before) => {
    const ended = before.refreshToken !== null && now.refreshToken === null
    const otherUser = who(before) !== null && who(now) !== null && who(before) !== who(now)
    if (ended || otherUser) forgetCachedData()
  })
}
