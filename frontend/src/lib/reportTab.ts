import { refreshTokenOnce } from '@/lib/api'
import { useAdminAuth } from '@/store/auth'

/**
 * LEGACY: every button of the Salary Sheet Report page opened its report in a NEW tab (document.forms[0].target = "_blank") that showed only that report. Here the new tab is a page of its own
 * (route /admin/report-tab/...) with no menu, header or buttons. It must not use the refresh token: refresh tokens rotate and a rotated token that is presented twice ends the whole sign-in, so two tabs
 * must never hold the same one. The opening tab therefore hands over only a fresh ACCESS token (memory only, about 20 minutes, like the legacy session) when the new tab asks for it with postMessage;
 * the new tab drops the refresh token that the browser copied into its sessionStorage.
 */
const READY = 'bcshrs-report-ready'
const SESSION = 'bcshrs-report-session'

const opened = new WeakSet<Window>()
const answering = new WeakSet<Window>()
let listening = false

/**
 * The opener side: answers "ready" of a tab THIS page opened (same origin, same window object) with a fresh access token, the user and the menus. ONE refresh per tab at a time (a new tab asks again every
 * few seconds until it is answered, and a slow server must not see the same refresh token twice) and the refresh itself is shared with every other refresh of this page (refreshTokenOnce).
 */
function listen() {
  if (listening) return
  listening = true
  window.addEventListener('message', async (e: MessageEvent) => {
    const w = e.source as Window | null
    if (e.origin !== window.location.origin || e.data?.type !== READY || !w || !opened.has(w) || answering.has(w)) return
    answering.add(w)
    try {
      const token = (await refreshTokenOnce('admin')) ?? useAdminAuth.getState().accessToken
      const s = useAdminAuth.getState()
      w.postMessage({ type: SESSION, accessToken: token, user: s.user, menus: s.menus }, window.location.origin)
    } catch {
      try { w.postMessage({ type: SESSION, accessToken: null, user: null, menus: [] }, window.location.origin) } catch { /* the tab is gone */ }
    } finally { answering.delete(w) }
  })
}

/** Opens `path` in a new tab. Call it straight from the click (before any await), or the browser blocks the window. null = the browser blocked it. */
export function openReportTab(path: string): Window | null {
  listen()
  const w = window.open(path, '_blank')
  if (w) opened.add(w)
  return w
}

/** Why a report tab has no session: it has no opening tab (it was opened on its own), or the opening tab did not hand one over (it is closed, or its sign-in has ended). */
export type SessionResult = 'ok' | 'no-opener' | 'refused'

/** The new tab's side: asks the opener for the session. */
export function receiveReportSession(timeoutMs = 20000): Promise<SessionResult> {
  // the refresh token the browser copied into this tab must never be used here
  try { sessionStorage.removeItem('bcshrs-admin-refresh') } catch { /* private mode */ }
  useAdminAuth.setState({ refreshToken: null })
  const opener = window.opener as Window | null
  if (!opener) return Promise.resolve('no-opener')
  return new Promise((resolve) => {
    const done = (r: SessionResult) => { window.removeEventListener('message', on); clearInterval(ask); clearTimeout(timer); resolve(r) }
    const on = (e: MessageEvent) => {
      if (e.origin !== window.location.origin || e.source !== opener || e.data?.type !== SESSION) return
      if (!e.data.accessToken || !e.data.user) return done('refused')
      useAdminAuth.setState({ accessToken: e.data.accessToken, refreshToken: null, user: e.data.user, menus: e.data.menus ?? [], booting: false })
      done('ok')
    }
    window.addEventListener('message', on)
    const send = () => { try { opener.postMessage({ type: READY }, window.location.origin) } catch { done('no-opener') } }
    send()
    const ask = setInterval(send, 3000)                                   // the opener answers one request at a time, so asking again is harmless
    const timer = setTimeout(() => done('refused'), timeoutMs)
  })
}

/** The names of the report-tab pages (title and h1 of the tab, WCAG 2.4.2 / 2.4.6): one per viewer (:kind) and per salary workflow stage. */
export const REPORT_NAMES: Record<string, string> = {
  'cost-analysis': 'Cost Analysis', 'salary-sheet': 'Salary Sheet', 'cost-center-detailed': 'Cost Center Detailed', 'location-costcenter-summary': 'Location Cost Center Summary',
  'vertical-cost-center-summary': 'Vertical Cost Center Summary', 'vertical-employee': 'Vertical Employee Salary Sheet', 'section-50': 'Section 50',
  creation: 'Salary Creation', review: 'Salary Review', approval: 'Salary Approval',
}
