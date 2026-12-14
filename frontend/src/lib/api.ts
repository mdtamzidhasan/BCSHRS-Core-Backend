import axios, { AxiosError, type AxiosInstance, type InternalAxiosRequestConfig } from 'axios'
import { authStore } from '@/store/auth'
import { forgetCachedData } from '@/lib/queryClient'
import type { Area, AuthUser, MeResponse, TokenResult } from './types'

const baseURL = import.meta.env.VITE_API_URL ?? 'http://localhost:5223'

/** Public client: login, OTP, register, forgot password ... (no token, no refresh logic). */
export const publicApi: AxiosInstance = axios.create({ baseURL })

const authPath = (area: Area) => (area === 'admin' ? '/api/admin/auth' : '/api/auth')

/** One refresh at a time per area; parallel 401s wait for the same promise. */
const refreshing: Partial<Record<Area, Promise<string | null>>> = {}

export async function refreshToken(area: Area): Promise<string | null> {
  const store = authStore(area)
  const rt = store.getState().refreshToken
  if (!rt) return null
  try {
    const { data } = await publicApi.post<TokenResult>(`${authPath(area)}/refresh`, { refreshToken: rt })
    store.getState().setTokens(data)
    return data.accessToken
  } catch {
    store.getState().clear()
    return null
  }
}

/**
 * Refresh once at a time: a caller that arrives while a refresh runs shares its result. Refresh tokens rotate and a rotated token that is presented a second time ends the whole sign-in (the server treats
 * it as theft), so two refreshes with the same token must never be in flight.
 */
export function refreshTokenOnce(area: Area): Promise<string | null> {
  refreshing[area] ??= refreshToken(area).finally(() => { delete refreshing[area] })
  return refreshing[area]!
}

function createAuthedApi(area: Area): AxiosInstance {
  const api = axios.create({ baseURL })
  const store = authStore(area)

  api.interceptors.request.use((cfg: InternalAxiosRequestConfig) => {
    const t = store.getState().accessToken
    if (t) cfg.headers.Authorization = `Bearer ${t}`
    return cfg
  })

  api.interceptors.response.use(undefined, async (err: AxiosError) => {
    const cfg = err.config as (InternalAxiosRequestConfig & { _retried?: boolean }) | undefined
    if (err.response?.status === 401 && cfg && !cfg._retried && store.getState().refreshToken) {
      cfg._retried = true
      const token = await refreshTokenOnce(area)
      if (token) {
        cfg.headers.Authorization = `Bearer ${token}`
        return api(cfg)
      }
    }
    return Promise.reject(err)
  })
  return api
}

export const memberApi = createAuthedApi('member')
export const adminApi = createAuthedApi('admin')
export const apiFor = (area: Area) => (area === 'admin' ? adminApi : memberApi)

/** The API answers errors as { message }. */
export function errorMessage(e: unknown, fallback = 'Something went wrong. Please try again.'): string {
  if (axios.isAxiosError(e)) {
    const d = e.response?.data as { message?: string; title?: string; errors?: Record<string, string[]> } | undefined
    if (d?.message) return d.message
    if (d?.errors) return Object.values(d.errors).flat()[0] ?? fallback
    if (!e.response) return 'Cannot reach the server.'
  }
  return fallback
}

/**
 * Restore the session after a page reload: refresh the access token with the stored refresh token, then load /me.
 * Resolves to true when a valid session exists.
 */
export async function bootSession(area: Area): Promise<boolean> {
  const store = authStore(area)
  const s = store.getState()
  if (s.user && s.accessToken) return true
  if (!s.refreshToken) { s.setBooting(false); return false }
  const token = s.accessToken ?? (await refreshToken(area))
  if (!token) { store.getState().setBooting(false); return false }
  try {
    const { data } = await apiFor(area).get<MeResponse<AuthUser>>(`${authPath(area)}/me`)
    store.getState().setSession(data.user, data.menus)
    return true
  } catch {
    store.getState().clear()
    return false
  }
}

/** Finish a login: start with an empty cache (nothing of an earlier sign-in on this tab), keep the tokens, then load the menu permissions. */
export async function completeLogin(area: Area, tokens: TokenResult): Promise<void> {
  const store = authStore(area)
  forgetCachedData()
  store.getState().setTokens(tokens)
  const { data } = await apiFor(area).get<MeResponse<AuthUser>>(`${authPath(area)}/me`)
  store.getState().setSession(data.user ?? tokens.user, data.menus)
}

// ---- sign-out across the tabs of this browser ------------------------------------------------------------------------------------------
// Every tab has its own sign-in (the refresh token is in the tab's sessionStorage). The legacy shared one cookie, so a sign-out in one tab signed out
// every tab of the browser; this keeps that: a sign-out is told to the other tabs (BroadcastChannel, same site only), and each of them ends its own
// sign-in on the server too. The member and the admin area are separate: a member sign-out does not touch admin tabs.
type AuthMessage = { type: 'logout'; area: Area }
const authChannel: BroadcastChannel | null = (() => { try { return typeof BroadcastChannel === 'undefined' ? null : new BroadcastChannel('bcshrs-auth') } catch { return null } })()

async function revoke(area: Area, rt: string | null) {
  if (rt) { try { await publicApi.post(`${authPath(area)}/logout`, { refreshToken: rt }) } catch { /* already gone */ } }
}

/** Sign out of this tab and (unless told not to) of every other tab of this browser in the same area. */
export async function logout(area: Area, opts: { otherTabs?: boolean } = {}): Promise<void> {
  const store = authStore(area)
  const rt = store.getState().refreshToken
  store.getState().clear()
  if (opts.otherTabs !== false) authChannel?.postMessage({ type: 'logout', area } satisfies AuthMessage)
  await revoke(area, rt)
}

/** "Sign out of all devices": ends every sign-in of the user on the server (all browsers, phones), then this tab and the other tabs here. */
export async function logoutAllDevices(area: Area): Promise<void> {
  await apiFor(area).post(`${authPath(area)}/logout-all`)
  authChannel?.postMessage({ type: 'logout', area } satisfies AuthMessage)
  authStore(area).getState().endWith('You signed out of all devices. Please sign in again.')
}

/** Listens for a sign-out in another tab of this browser; this tab then ends its own sign-in. Returns the unsubscribe function. */
export function listenForSignOut(area: Area): () => void {
  if (!authChannel) return () => {}
  const onMessage = (e: MessageEvent<AuthMessage>) => {
    if (e.data?.type !== 'logout' || e.data.area !== area) return
    const store = authStore(area)
    const rt = store.getState().refreshToken
    if (!rt && !store.getState().user) return
    store.getState().endWith('You signed out in another tab. Please sign in again.')
    void revoke(area, rt)
  }
  authChannel.addEventListener('message', onMessage)
  return () => authChannel.removeEventListener('message', onMessage)
}

export { authPath }
