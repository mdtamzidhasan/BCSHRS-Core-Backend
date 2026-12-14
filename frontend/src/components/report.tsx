import { useEffect, useId, useRef, type ReactNode, type RefObject } from 'react'
import { errorMessage } from '@/lib/api'

/** The text of an API error, also when the answer was a Blob (a failed PDF request): `{ message }` of the JSON, else the generic text. */
export async function apiMessage(e: unknown): Promise<string> {
  const data = (e as { response?: { data?: unknown } })?.response?.data
  if (data instanceof Blob) {
    try { return (JSON.parse(await data.text()) as { message?: string }).message ?? errorMessage(e) } catch { return errorMessage(e) }
  }
  return errorMessage(e)
}

/** Print a PDF through a hidden frame (the legacy opened a print window with the report). */
export function printPdf(blob: Blob) {
  const url = URL.createObjectURL(blob)
  const f = document.createElement('iframe')
  f.setAttribute('aria-hidden', 'true')
  f.setAttribute('tabindex', '-1')
  f.style.cssText = 'position:fixed;right:0;bottom:0;width:0;height:0;border:0'
  f.src = url
  f.onload = () => { f.contentWindow?.focus(); f.contentWindow?.print(); setTimeout(() => { f.remove(); URL.revokeObjectURL(url) }, 60000) }
  document.body.appendChild(f)
}

const FOCUSABLE = 'a[href],button:not([disabled]),input:not([disabled]),select:not([disabled]),textarea:not([disabled]),iframe,[tabindex]:not([tabindex="-1"])'

/**
 * A modal window (WCAG 2.1.1, 2.1.2, 2.4.3): the focus moves into it, Tab and Shift+Tab stay inside it (also when the focus leaves a PDF frame at its end), Escape closes it and the focus returns to the
 * element that opened it. The title is read by screen readers (it is the dialog's name).
 */
export function Modal({ title, onClose, children, wide }: { title: string; onClose: () => void; children: ReactNode; wide?: boolean }) {
  const id = useId()
  const box = useRef<HTMLDivElement>(null)
  const closeRef = useRef(onClose)
  closeRef.current = onClose
  useEffect(() => {
    const opener = document.activeElement as HTMLElement | null
    const items = () => Array.from(box.current?.querySelectorAll<HTMLElement>(FOCUSABLE) ?? []).filter((x) => x.getClientRects().length > 0)
    box.current?.focus()
    const key = (e: KeyboardEvent) => {
      if (e.key === 'Escape') { closeRef.current(); return }
      if (e.key !== 'Tab' || !box.current) return
      const list = items()
      if (list.length === 0) { e.preventDefault(); return }
      const first = list[0], last = list[list.length - 1], active = document.activeElement
      if (e.shiftKey && (active === first || active === box.current)) { e.preventDefault(); last.focus() }
      else if (!e.shiftKey && active === last) { e.preventDefault(); first.focus() }
      else if (!box.current.contains(active)) { e.preventDefault(); first.focus() }
    }
    // focus that leaves the window without a key press in this page (Tab out of the end of a PDF frame): bring it back
    const focusin = (e: FocusEvent) => {
      if (box.current && e.target instanceof Node && !box.current.contains(e.target)) (items()[0] ?? box.current).focus()
    }
    window.addEventListener('keydown', key)
    document.addEventListener('focusin', focusin)
    return () => { window.removeEventListener('keydown', key); document.removeEventListener('focusin', focusin); opener?.focus?.() }
  }, [])
  return (
    <div className="fixed inset-0 z-40 grid place-items-center bg-black/50 p-4" onMouseDown={(e) => { if (e.target === e.currentTarget) onClose() }}>
      <div ref={box} tabIndex={-1} role="dialog" aria-modal="true" aria-labelledby={id} className={`card flex max-h-[92vh] w-full flex-col outline-none ${wide ? 'max-w-5xl' : 'max-w-3xl'}`}>
        <h2 id={id} className="sr-only">{title}</h2>
        {children}
      </div>
    </div>
  )
}

/**
 * The PDF of a report in a frame. A PDF viewer keeps the keyboard focus for itself: Escape does not reach this page while the focus is inside it, so the frame is described (screen readers read it
 * with the frame) and Tab leaves it at its end, where the window takes the focus back (see <see cref="Modal"/>).
 */
export function PdfFrame({ url, title, frameRef }: { url: string; title: string; frameRef?: RefObject<HTMLIFrameElement | null> }) {
  const hint = useId()
  return (
    <>
      <p id={hint} className="sr-only">The report is shown as a PDF document. Press Tab to move through it and out of it. The Escape key closes this window only while the focus is outside the PDF; the Close button is the first button of the window.</p>
      <iframe ref={frameRef} title={title} aria-describedby={hint} src={`${url}#toolbar=0&navpanes=0`} className="h-[70vh] w-full rounded border border-line bg-white" />
    </>
  )
}
