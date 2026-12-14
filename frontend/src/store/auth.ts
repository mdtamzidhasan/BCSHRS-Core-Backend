import { create } from 'zustand'
import type { Area, AuthUser, RoleMenu, TokenResult } from '@/lib/types'

/**
 * One auth store per area (member / admin = two separate sessions, as in Laravel's two guards).
 * Access token: memory only. Refresh token: sessionStorage (survives a page reload in the tab, gone when the tab closes —
 * the legacy 20/40-minute session behaviour; the "stay signed in" option is a later, flag-controlled app feature).
 */
export interface AuthState {
  area: Area
  accessToken: string | null
  refreshToken: string | null
  user: AuthUser | null
  menus: RoleMenu[]
  /** true while the first /me (or refresh) after a page load is still running */
  booting: boolean
  /** epoch ms when the refresh token (= the sign-in) ends; null when unknown. The session-timeout warning counts down to it. */
  sessionExpiresAt: number | null
  /** true after the sign-in ran out of time (the timer of SessionTimeout): the login page says so (WCAG 2.2.1) */
  timedOut: boolean
  /** why the sign-in ended when it was not this tab's own choice (signed out in another tab, of all devices): the login page says it */
  notice: string | null
  setTokens: (t: Pick<TokenResult, 'accessToken' | 'refreshToken'> & { user?: AuthUser; refreshExpiresInSeconds?: number }) => void
  setSession: (user: AuthUser, menus: RoleMenu[] | null) => void
  setBooting: (b: boolean) => void
  clear: () => void
  /** clear() because the time is up */
  expire: () => void
  /** clear() and tell the login page why (e.g. "You signed out in another tab.") */
  endWith: (notice: string) => void
}

const key = (area: Area) => `bcshrs-${area}-refresh`

function readRefresh(area: Area): string | null {
  try { return sessionStorage.getItem(key(area)) } catch { return null }
}
function writeRefresh(area: Area, v: string | null) {
  try { v ? sessionStorage.setItem(key(area), v) : sessionStorage.removeItem(key(area)) } catch { /* private mode */ }
}

function makeStore(area: Area) {
  return create<AuthState>((set) => ({
    area,
    accessToken: null,
    refreshToken: readRefresh(area),
    user: null,
    menus: [],
    booting: readRefresh(area) !== null,
    sessionExpiresAt: null,
    timedOut: false,
    notice: null,
    setTokens: (t) => {
      writeRefresh(area, t.refreshToken)
      set((s) => ({
        accessToken: t.accessToken, refreshToken: t.refreshToken, user: t.user ?? s.user,
        sessionExpiresAt: t.refreshExpiresInSeconds ? Date.now() + t.refreshExpiresInSeconds * 1000 : s.sessionExpiresAt,
      }))
    },
    setSession: (user, menus) => set({ user, menus: menus ?? [], booting: false, timedOut: false, notice: null }),
    setBooting: (booting) => set({ booting }),
    clear: () => {
      writeRefresh(area, null)
      set({ accessToken: null, refreshToken: null, user: null, menus: [], booting: false, sessionExpiresAt: null, timedOut: false, notice: null })
    },
    expire: () => {
      writeRefresh(area, null)
      set({ accessToken: null, refreshToken: null, user: null, menus: [], booting: false, sessionExpiresAt: null, timedOut: true, notice: null })
    },
    endWith: (notice) => {
      writeRefresh(area, null)
      set({ accessToken: null, refreshToken: null, user: null, menus: [], booting: false, sessionExpiresAt: null, timedOut: false, notice })
    },
  }))
}

export const useMemberAuth = makeStore('member')
export const useAdminAuth = makeStore('admin')

export const authStore = (area: Area) => (area === 'admin' ? useAdminAuth : useMemberAuth)
export const useAuth = (area: Area) => authStore(area)()
