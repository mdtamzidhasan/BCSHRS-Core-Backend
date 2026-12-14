import { useEffect, type RefObject } from 'react'

/** Printable width of an A4 page with 8 mm margins, in CSS pixels (96 per inch). */
const PORTRAIT = Math.floor(((210 - 16) / 25.4) * 96)
const LANDSCAPE = Math.floor(((297 - 16) / 25.4) * 96)
/** A table that is already narrow is enlarged to fill the width, but not beyond this. */
const MAX_ZOOM = 1.35
/** Leave a little room: a border or a rounding must never push the last column off the page. */
const SAFETY = 0.97

/**
 * LEGACY: Ctrl+P on a viewer printed the whole table. Here the table scrolls sideways on screen, so just before the browser prints the report gets the class .print-fit--on (see index.css), the
 * natural width of its widest table is measured with the print rules on, and the page (A4 portrait, or landscape when the table is wide) and a zoom are chosen so that EVERY column is on the page
 * width, however many columns the report has. After printing everything is put back.
 */
export function usePrintFit(ref: RefObject<HTMLElement | null>) {
  useEffect(() => {
    const el = ref.current
    if (!el) return
    const page = document.createElement('style')
    page.setAttribute('data-print-fit', '')

    const before = () => {
      el.style.setProperty('--print-zoom', '1')
      el.classList.add('print-fit--on')
      const widths = Array.from(el.querySelectorAll('table')).map((t) => t.getBoundingClientRect().width)
      const natural = Math.max(1, ...widths)
      const landscape = PORTRAIT / natural < 0.75
      const zoom = Math.min(MAX_ZOOM, ((landscape ? LANDSCAPE : PORTRAIT) * SAFETY) / natural)
      el.style.setProperty('--print-zoom', String(zoom))
      page.textContent = `@page { size: A4 ${landscape ? 'landscape' : 'portrait'}; margin: 8mm; }`
      document.head.appendChild(page)
    }
    const after = () => {
      el.classList.remove('print-fit--on')
      el.style.removeProperty('--print-zoom')
      page.remove()
    }
    window.addEventListener('beforeprint', before)
    window.addEventListener('afterprint', after)
    return () => { window.removeEventListener('beforeprint', before); window.removeEventListener('afterprint', after); after() }
  }, [ref])
}
