import { useState } from 'react'
import { Link, NavLink, Outlet, useMatches } from 'react-router-dom'
import { SkipLink, ThemeToggle } from '@/components/ui'
import { usePageA11y } from '@/components/usePageA11y'

// LEGACY: Site.Master / Bcs.Master top menu
const links = [
  { to: '/', label: 'Home', end: true },
  { to: '/terms-and-use', label: 'Terms of Use' },
  { to: '/privacy-statement', label: 'Privacy Statement' },
  { to: '/about', label: 'About' },
  { to: '/quick-contact', label: 'Help' },
  { to: '/contact', label: 'Contact' },
  { to: '/accessibility', label: 'Accessibility' },
]

export default function PublicLayout() {
  const [open, setOpen] = useState(false)
  usePageA11y()
  // A route marked handle={{ wide: true }} (the landing page) fills the full width instead of the centred container.
  const wide = useMatches().some((m) => (m.handle as { wide?: boolean } | undefined)?.wide)
  return (
    <div className="flex min-h-screen flex-col">
      <SkipLink />
      {/* WCAG 1.3.1: the top bar is the banner landmark with the main navigation inside it */}
      <header className="border-b border-line-soft bg-surface shadow-sm">
      <nav aria-label="Main">
        <div className="mx-auto flex max-w-6xl items-center gap-3 px-4 py-3">
          <Link to="/" className="text-lg font-bold text-brand-ink">BCSHRS</Link>
          <ul className="ml-auto hidden items-center gap-1 lg:flex">
            {links.map((l) => (
              <li key={l.to}>
                <NavLink to={l.to} end={l.end} className={({ isActive }) => `rounded-md px-3 py-2 text-sm ${isActive ? 'font-semibold text-brand-ink' : 'text-ink hover:text-brand-ink'}`}>
                  {l.label}
                </NavLink>
              </li>
            ))}
          </ul>
          <Link to="/login" className="btn-brand ml-auto hidden px-4 py-1.5 lg:ml-2 lg:inline-flex">Sign in</Link>
          <ThemeToggle className="lg:ml-1" />
          <button type="button" className="grid h-9 w-9 place-items-center rounded-md border border-line lg:hidden" aria-expanded={open} aria-controls="public-menu" onClick={() => setOpen((o) => !o)} aria-label="Toggle menu">
            <i className="bi bi-list" aria-hidden="true" />
          </button>
        </div>
        {/* the small-screen menu (always in the page, hidden when closed, so aria-controls has its target); it also has Sign in, like the wide menu */}
        <ul id="public-menu" hidden={!open} className="border-t border-line-soft px-4 py-2 lg:hidden">
          {links.map((l) => (
            <li key={l.to}><NavLink to={l.to} onClick={() => setOpen(false)} className="block py-2 text-sm text-ink">{l.label}</NavLink></li>
          ))}
          <li><Link to="/login" onClick={() => setOpen(false)} className="block py-2 text-sm font-semibold text-brand-ink">Sign in</Link></li>
        </ul>
      </nav>
      </header>

      {wide ? (
        <main id="main-content" tabIndex={-1} className="flex-1 outline-none"><Outlet /></main>
      ) : (
        <main id="main-content" tabIndex={-1} className="flex flex-1 items-center py-10 outline-none">
          <div className="mx-auto w-full max-w-6xl px-4"><Outlet /></div>
        </main>
      )}

      <footer className="border-t border-line-soft py-4 text-center text-sm text-muted">
        &copy; {new Date().getFullYear()} Business Consulting Services
      </footer>
    </div>
  )
}
