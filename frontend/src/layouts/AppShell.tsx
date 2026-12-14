import { useEffect, useLayoutEffect, useRef, useState, type ReactNode } from 'react'
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom'
import { BrandLogo, SkipLink, ThemeToggle } from '@/components/ui'
import { usePageA11y } from '@/components/usePageA11y'
import SessionTimeout from '@/components/SessionTimeout'
import { ConfirmDialog } from '@/components/admin'
import { errorMessage, listenForSignOut, logout, logoutAllDevices } from '@/lib/api'
import { useAuth } from '@/store/auth'
import type { Area } from '@/lib/types'

export interface NavItem { to: string; label: string; icon: string; end?: boolean }
/** An entry of the collapsed menu: a single page, or a menu GROUP (the icon of the parent; a click opens its pages). */
export type RailEntry = NavItem | { group: string; icon: string; children: NavItem[] }

const SIDEBAR_KEY = 'bcshrs-sidebar-hidden'

const railIdle = 'text-ink hover:bg-surface-2'
const railBase = 'grid h-10 w-10 place-items-center rounded-lg text-lg transition'
const railLink = ({ isActive }: { isActive: boolean }) => `${railBase} ${isActive ? 'bg-brand-soft text-brand-ink' : railIdle}`

/** The icon of a menu group in the collapsed menu. A click opens a panel beside the strip with the pages of the group (Escape or a click elsewhere closes it, the focus returns to the icon). */
function RailGroup({ entry }: { entry: { group: string; icon: string; children: NavItem[] } }) {
  const { pathname } = useLocation()
  const [open, setOpen] = useState(false)
  const [top, setTop] = useState(0)
  const button = useRef<HTMLButtonElement>(null)
  const panel = useRef<HTMLDivElement>(null)
  const active = entry.children.some((c) => c.to === pathname)

  useEffect(() => { setOpen(false) }, [pathname])
  useEffect(() => {
    if (!open) return
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') { setOpen(false); button.current?.focus() } }
    const onDown = (e: MouseEvent) => { if (!panel.current?.contains(e.target as Node) && !button.current?.contains(e.target as Node)) setOpen(false) }
    document.addEventListener('keydown', onKey)
    document.addEventListener('mousedown', onDown)
    return () => { document.removeEventListener('keydown', onKey); document.removeEventListener('mousedown', onDown) }
  }, [open])
  useEffect(() => { if (open) panel.current?.querySelector<HTMLElement>('a')?.focus() }, [open])

  const toggle = () => { setTop(Math.max(8, Math.min(button.current?.getBoundingClientRect().top ?? 8, window.innerHeight - 120))); setOpen((o) => !o) }
  return (
    <li className="relative">
      <button ref={button} type="button" onClick={toggle} aria-expanded={open} aria-haspopup="true" aria-label={entry.group} title={entry.group}
        className={`${railBase} ${active || open ? 'bg-brand-soft text-brand-ink' : railIdle}`}>
        <i className={`bi ${entry.icon}`} aria-hidden />
      </button>
      {open && (
        <div ref={panel} role="group" aria-label={entry.group} style={{ position: 'fixed', left: 'var(--rail-w)', top, maxHeight: `calc(100vh - ${top + 8}px)` }}
          className="z-40 w-64 overflow-y-auto rounded-r-lg border border-line-soft bg-surface p-2 shadow-lg">
          <p className="px-2 pb-1 text-xs font-semibold uppercase tracking-wide text-muted">{entry.group}</p>
          <ul className="space-y-0.5">
            {entry.children.map((c) => (
              <li key={c.to}>
                <NavLink to={c.to} end={c.end} className={({ isActive }) => `flex items-center gap-2 rounded-md px-2 py-1.5 text-sm ${isActive ? 'bg-brand-soft font-semibold text-brand-ink' : 'text-ink hover:bg-surface-2'}`}>
                  <i className={`bi ${c.icon}`} aria-hidden /> {c.label}
                </NavLink>
              </li>
            ))}
          </ul>
        </div>
      )}
    </li>
  )
}

/**
 * Shared shell of the member and admin areas: header with the BCSHRS wordmark and theme toggle; sidebar with the collapse button at its top edge (above the scrolling part), the Welcome box and the menu;
 * content on the right. Collapsed, the sidebar is a narrow white strip with only icons - one icon per menu GROUP (a click opens the pages of the group) - every icon with its name as tooltip and accessible name.
 */
export default function AppShell({ area, items, footerItems, extra, banner, rail }: {
  area: Area
  items: NavItem[]
  footerItems: NavItem[]
  extra?: ReactNode
  banner?: ReactNode
  /** The entries of the collapsed menu; default: the items. */
  rail?: RailEntry[]
}) {
  const { user } = useAuth(area)
  const navigate = useNavigate()
  usePageA11y()
  const [hidden, setHidden] = useState(() => { try { return localStorage.getItem(SIDEBAR_KEY) === '1' } catch { return false } })
  const [mobileOpen, setMobileOpen] = useState(false)
  // the wordmark is centred over the sidebar column below it; the theme toggle gets the same gap on the right (wide screens)
  const logo = useRef<HTMLAnchorElement>(null)
  const [gap, setGap] = useState(16)
  useLayoutEffect(() => {
    const measure = () => {
      const w = logo.current?.getBoundingClientRect().width ?? 0
      const column = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--sidebar-w')) || 270
      setGap(Math.max(16, Math.round((column - w) / 2)))
    }
    measure()
    const ro = new ResizeObserver(measure)
    if (logo.current) ro.observe(logo.current)
    return () => ro.disconnect()
  }, [])

  useEffect(() => { try { localStorage.setItem(SIDEBAR_KEY, hidden ? '1' : '0') } catch { /* ignore */ } }, [hidden])
  // a sign-out in another tab of this browser signs this tab out too (as the legacy cookie did); the login page then says why
  useEffect(() => listenForSignOut(area), [area])
  const [allOpen, setAllOpen] = useState(false)
  const [allBusy, setAllBusy] = useState(false)
  const [allError, setAllError] = useState('')
  const signOutAll = async () => {
    setAllBusy(true); setAllError('')
    try { await logoutAllDevices(area) } catch (e) { setAllError(errorMessage(e)); setAllBusy(false) }
  }

  const link = (i: NavItem) => (
    <li key={i.to}>
      <NavLink
        to={i.to}
        end={i.end}
        onClick={() => setMobileOpen(false)}
        className={({ isActive }) =>
          `flex items-center gap-3 rounded-lg px-3 py-2 text-sm transition ${isActive ? 'bg-brand-soft font-semibold text-brand-ink' : 'text-ink hover:bg-surface-2'}`}
      >
        <i className={`bi ${i.icon}`} aria-hidden /> {i.label}
      </NavLink>
    </li>
  )

  const userName = user && 'userName' in user ? user.userName : ''
  const signOut = async () => { await logout(area); navigate(area === 'admin' ? '/admin/login' : '/login', { replace: true }) }
  const signOutLabel = area === 'admin' ? 'Sign out' : 'Logout'
  const signOutAllLabel = area === 'admin' ? 'Sign out of all devices' : 'Logout from all devices'
  const railEntries: RailEntry[] = rail ?? items
  const menuLabel = area === 'admin' ? 'Admin menu' : 'Member menu'

  return (
    <div className="flex min-h-screen flex-col lg:h-screen lg:overflow-hidden print:h-auto print:overflow-visible">
      <SkipLink />
      <SessionTimeout area={area} />
      {allOpen && (
        <ConfirmDialog
          title={signOutAllLabel}
          message={allError || 'This ends your sign-in on every browser, tab and phone, including this one. Other devices are signed out within at most 20 minutes.'}
          confirmLabel={signOutAllLabel} cancelLabel="Cancel" tone="danger" busy={allBusy}
          onConfirm={() => void signOutAll()} onCancel={() => setAllOpen(false)}
        />
      )}
      <header style={{ ['--hdr-gap' as string]: `${gap}px` }} className="sticky top-0 z-30 flex items-center gap-3 border-b border-line-soft bg-surface px-4 py-2 shadow-sm lg:pl-0 lg:pr-[var(--hdr-gap)]">
        <div className="flex lg:w-[var(--sidebar-w)] lg:shrink-0 lg:justify-center">
          <Link ref={logo} to={area === 'admin' ? '/admin/home' : '/member/dashboard'}><BrandLogo /></Link>
        </div>
        <ThemeToggle className="ml-auto" />
      </header>
      {banner}

      {/* phone / tablet: the menu above the page (stacked); wide screen: the menu beside it */}
      <div className="flex flex-1 flex-col lg:min-h-0 lg:flex-row print:overflow-visible">
        <aside aria-label="Sidebar" className={`flex w-full shrink-0 flex-col border-b border-line-soft bg-surface lg:border-b-0 lg:border-r print:hidden ${hidden ? 'lg:w-[var(--rail-w)]' : 'lg:w-[var(--sidebar-w)]'}`}>
          {/* the top row (does not scroll): the Welcome box and, on a wide screen, the collapse button on the same line; collapsed, the button alone */}
          <div className={`flex shrink-0 items-center gap-2 ${hidden ? 'p-3 lg:justify-center lg:px-2' : 'p-3'}`}>
            <div className={`flex min-w-0 flex-1 items-center gap-2 rounded-lg bg-brand-soft px-3 py-2 text-sm text-ink ${hidden ? 'lg:hidden' : ''}`}>
              <span className="grid h-8 w-8 shrink-0 place-items-center rounded-full bg-brand text-white"><i className="bi bi-person-fill" aria-hidden="true" /></span>
              <span className="truncate">Welcome <b className="text-brand-ink">{userName || 'User'}</b>!</span>
            </div>
            <button type="button" onClick={() => setHidden((h) => !h)} aria-label={hidden ? 'Show the menu' : 'Hide the menu'} aria-expanded={!hidden} title={hidden ? 'Show the menu' : 'Hide the menu'}
              className="hidden h-8 w-8 shrink-0 place-items-center rounded-md border border-line bg-surface-2 text-ink hover:bg-brand-soft lg:grid">
              <i className={`bi ${hidden ? 'bi-chevron-double-right' : 'bi-chevron-double-left'}`} aria-hidden />
            </button>
          </div>

          <div className="min-h-0 flex-1 lg:overflow-y-auto">
            {/* the full menu (always on a phone; on a wide screen unless collapsed) */}
            <div className={hidden ? 'lg:hidden' : ''}>
              <button type="button" className="btn-report mx-3 mb-2 w-[calc(100%-1.5rem)] lg:hidden" onClick={() => setMobileOpen((o) => !o)} aria-expanded={mobileOpen}>
                <i className="bi bi-list" aria-hidden="true" /> Menu
              </button>

              <nav aria-label={menuLabel} className={`${mobileOpen ? 'block' : 'hidden'} px-3 pb-4 lg:block`}>
                <ul className="space-y-1">{items.map(link)}</ul>
                {extra}
                <hr className="my-3 border-line-soft" />
                <ul className="space-y-1">
                  {footerItems.map(link)}
                  <li>
                    <button type="button" onClick={signOut} className="flex w-full items-center gap-3 rounded-lg px-3 py-2 text-left text-sm text-ink hover:bg-surface-2">
                      <i className="bi bi-box-arrow-right" aria-hidden /> {signOutLabel}
                    </button>
                  </li>
                  <li>
                    <button type="button" onClick={() => { setAllError(''); setAllOpen(true) }} className="flex w-full items-center gap-3 rounded-lg px-3 py-2 text-left text-sm text-ink hover:bg-surface-2">
                      <i className="bi bi-phone" aria-hidden /> {signOutAllLabel}
                    </button>
                  </li>
                </ul>
              </nav>
            </div>

            {/* the collapsed menu: one icon per group (wide screens) */}
            {hidden && (
              <div className="hidden min-h-full flex-col items-center pb-2 lg:flex">
                <nav aria-label={menuLabel} className="flex flex-1 flex-col items-center">
                  <ul className="flex flex-col items-center gap-1">
                    {railEntries.map((e, n) => 'group' in e
                      ? <RailGroup key={`g-${e.group}-${n}`} entry={e} />
                      : <li key={`${e.to}-${n}`}><NavLink to={e.to} end={e.end} className={railLink} title={e.label} aria-label={e.label}><i className={`bi ${e.icon}`} aria-hidden /></NavLink></li>)}
                  </ul>
                </nav>
                <ul className="mt-3 flex flex-col items-center gap-1 border-t border-line-soft pt-3">
                  {footerItems.map((i) => (
                    <li key={i.to}><NavLink to={i.to} end={i.end} className={railLink} title={i.label} aria-label={i.label}><i className={`bi ${i.icon}`} aria-hidden /></NavLink></li>
                  ))}
                  <li><button type="button" onClick={signOut} className={`${railBase} ${railIdle}`} title={signOutLabel} aria-label={signOutLabel}><i className="bi bi-box-arrow-right" aria-hidden /></button></li>
                  <li><button type="button" onClick={() => { setAllError(''); setAllOpen(true) }} className={`${railBase} ${railIdle}`} title={signOutAllLabel} aria-label={signOutAllLabel}><i className="bi bi-phone" aria-hidden /></button></li>
                  <li><span className="grid h-9 w-9 place-items-center rounded-full bg-brand text-white" role="img" aria-label={`Signed in as ${userName || 'User'}`} title={`Signed in as ${userName || 'User'}`}><i className="bi bi-person-fill" aria-hidden /></span></li>
                </ul>
              </div>
            )}
          </div>
        </aside>

        <main id="main-content" tabIndex={-1} className="min-w-0 flex-1 p-4 outline-none lg:overflow-y-auto lg:p-6 print:overflow-visible"><Outlet /></main>
      </div>
    </div>
  )
}
