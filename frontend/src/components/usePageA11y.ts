import { useEffect, useRef } from 'react'
import { useLocation } from 'react-router-dom'

/**
 * Single-page apps do not reload, so on every route change: the document title becomes "<page heading> – BCSHRS" (WCAG 2.4.2)
 * and, after the first page, keyboard focus moves to the page content so a screen-reader user hears the new page (2.4.3).
 * A page that shows only a loading skeleton has no heading yet: the title is set again when the heading appears.
 */
export function usePageA11y() {
  const { pathname } = useLocation()
  const first = useRef(true)
  useEffect(() => {
    const main = document.getElementById('main-content')
    const setTitle = () => {
      const heading = document.querySelector('main h1, main h2')?.textContent?.trim()
      document.title = heading ? `${heading} – BCSHRS` : 'BCSHRS'
    }
    const t = setTimeout(() => {
      setTitle()
      if (!first.current) main?.focus()
      first.current = false
    }, 150)
    const watch = main ? new MutationObserver(setTitle) : null
    watch?.observe(main!, { childList: true, subtree: true })
    return () => { clearTimeout(t); watch?.disconnect() }
  }, [pathname])
}
