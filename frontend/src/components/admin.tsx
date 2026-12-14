import { useEffect, useId, useRef, useState, type ReactNode } from 'react'
import { Navigate } from 'react-router-dom'
import { errorMessage } from '@/lib/api'
import { useMenuPermission } from '@/lib/menus'
import { BusyLabel } from './ui'

export function PageHeader({ title, subtitle, actions }: { title: string; subtitle?: string; actions?: ReactNode }) {
  return (
    <div className="mb-5 flex flex-wrap items-end justify-between gap-3">
      <div>
        {subtitle && <p className="mb-1 text-xs uppercase tracking-wide text-muted">{subtitle}</p>}
        <h1 className="text-2xl font-semibold text-ink">{title}</h1>
      </div>
      {actions}
    </div>
  )
}

export type Flash = { kind: 'success' | 'danger'; text: string } | null

/** A success / error message. It stays until the user closes it or the next action replaces it (WCAG 2.2.1: no timed disappearance). Use `flash.ok(msg)`, `flash.fail(err)`. */
export function useFlash() {
  const [flash, setFlash] = useState<Flash>(null)
  return {
    flash,
    ok: (text: string) => setFlash({ kind: 'success', text }),
    error: (text: string) => setFlash({ kind: 'danger', text }),
    fail: (e: unknown) => setFlash({ kind: 'danger', text: errorMessage(e) }),
    clear: () => setFlash(null),
  }
}

export function FlashBar({ flash }: { flash: Flash }) {
  const [closed, setClosed] = useState<Flash>(null)
  if (!flash || flash === closed) return null
  return (
    <div className={`${flash.kind === 'success' ? 'alert-success' : 'alert-danger'} mb-4 flex items-start justify-between gap-3`} role={flash.kind === 'success' ? 'status' : 'alert'}>
      <span>{flash.text}</span>
      <button type="button" className="shrink-0 rounded px-1 text-lg leading-none" aria-label="Close message" onClick={() => setClosed(flash)}><span aria-hidden="true">&times;</span></button>
    </div>
  )
}

/** Table with the green header of the Laravel data tables; scrolls sideways on a phone. */
export function DataTable({ head, children, empty, nowrap, caption }: { head: ReactNode[]; children: ReactNode; empty?: string; nowrap?: boolean; caption?: string }) {
  // nowrap: every cell stays on one line (wide tables such as the user list); the card scrolls sideways only when the screen is narrower than the table.
  // WCAG 2.4.6: the scroll region is named after the table's caption (not a generic "Table") so several tables on one page can be told apart.
  const capId = useId()
  const columns = head.filter((h): h is string => typeof h === 'string' && h !== '').join(', ')
  const capText = caption ?? (columns ? `Columns: ${columns}` : '')
  return (
    <div className="card relative overflow-x-auto" tabIndex={0} role="region" {...(capText ? { 'aria-labelledby': capId } : { 'aria-label': 'Table (scrollable)' })}>
      <table className={`w-full border-collapse text-sm ${nowrap ? 'min-w-max whitespace-nowrap' : 'min-w-lg'}`}>
        {capText && <caption id={capId} className="sr-only">{capText}</caption>}
        <thead>
          <tr>{head.map((h, i) => <th key={i} scope="col" className="border border-white/40 bg-thead px-3 py-2 text-left font-semibold text-white">{h === '' ? <span className="sr-only">Actions</span> : h}</th>)}</tr>
        </thead>
        <tbody className={`[&_td]:border [&_td]:border-line [&_td]:text-ink [&_tr:nth-child(even):not([class*=bg-])]:bg-black/[0.03] ${nowrap ? '[&_td]:px-2.5 [&_td]:py-1.5' : '[&_td]:px-3 [&_td]:py-2'}`}>
          {children}
          {empty && <tr><td colSpan={head.length} className="text-center! text-muted!">{empty}</td></tr>}
        </tbody>
      </table>
    </div>
  )
}

export function ConfirmDialog({ title, message, confirmLabel = 'Delete', cancelLabel = 'Cancel', tone = 'danger', closeOnEscape = true, busy, onConfirm, onCancel }: {
  title: string; message: string; confirmLabel?: string; cancelLabel?: string; tone?: 'danger' | 'brand'; closeOnEscape?: boolean; busy?: boolean; onConfirm: () => void; onCancel: () => void
}) {
  const box = useRef<HTMLDivElement>(null)
  const cancelButton = useRef<HTMLButtonElement>(null)
  const titleId = useId()
  const messageId = useId()
  const cancelRef = useRef(onCancel)          // the parent passes a new function on every render: keep the effect below running once
  cancelRef.current = onCancel
  const closeOnEscapeRef = useRef(closeOnEscape)
  closeOnEscapeRef.current = closeOnEscape
  // WCAG 2.4.3 / 2.1.2: focus moves into the dialog (on the safe button), Tab stays inside, Escape closes, and focus returns to where it was.
  useEffect(() => {
    const opener = document.activeElement as HTMLElement | null
    cancelButton.current?.focus()
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') { if (closeOnEscapeRef.current) cancelRef.current(); return }
      if (e.key !== 'Tab' || !box.current) return
      const items = Array.from(box.current.querySelectorAll<HTMLElement>('button:not([disabled])'))
      if (items.length === 0) { e.preventDefault(); return }
      const first = items[0], last = items[items.length - 1]
      if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus() }
      else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus() }
      else if (!box.current.contains(document.activeElement)) { e.preventDefault(); first.focus() }
    }
    window.addEventListener('keydown', onKey)
    return () => { window.removeEventListener('keydown', onKey); opener?.focus?.() }
  }, [])
  return (
    <div className="fixed inset-0 z-40 grid place-items-center bg-black/50 p-4" role="alertdialog" aria-modal="true" aria-labelledby={titleId} aria-describedby={messageId}>
      <div ref={box} className="card w-full max-w-sm p-6">
        <h2 id={titleId} className="mb-2 text-lg font-semibold text-ink">{title}</h2>
        <p id={messageId} className="mb-5 text-sm text-muted">{message}</p>
        <div className="flex justify-end gap-2">
          <button ref={cancelButton} type="button" className="btn-cancel" onClick={onCancel} disabled={busy}>{cancelLabel === 'Cancel' && <i className="bi bi-x-circle" aria-hidden="true" />}{cancelLabel}</button>
          <button aria-busy={busy || undefined} type="button" className={tone === 'danger' ? 'btn bg-red-600 text-white hover:bg-red-700' : 'btn-brand'} onClick={onConfirm} disabled={busy}><BusyLabel busy={busy}>{confirmLabel}</BusyLabel></button>
        </div>
      </div>
    </div>
  )
}

/** Page gate: like Laravel's 'web-menu:<code>' middleware — the role's menu row must be Active, else the no-privilege page. `alt` = a second menu that opens the same page (either one is enough). */
export function RequireMenu({ menuId, alt, children }: { menuId: number; alt?: number; children: ReactNode }) {
  const first = useMenuPermission(menuId)
  const second = useMenuPermission(alt ?? -1)
  return first.read || (alt !== undefined && second.read) ? <>{children}</> : <Navigate to="/admin/no-privilege" replace />
}

/** The page buttons of the legacy DataTables list: every page up to 7, otherwise the first, the last, the neighbours and "…". */
function pageButtons(current: number, count: number): (number | '…')[] {
  if (count <= 7) return Array.from({ length: count }, (_, i) => i + 1)
  if (current <= 4) return [1, 2, 3, 4, 5, '…', count]
  if (current >= count - 3) return [1, '…', count - 4, count - 3, count - 2, count - 1, count]
  return [1, '…', current - 1, current, current + 1, '…', count]
}

/**
 * The pager of a long list (the "Show N entries" list on the left, the count line, Previous / page numbers / Next - the look of the legacy DataTables grids). Server-side paging: the parent owns `page` and
 * `pageSize` and asks the API for that page. Accessible: a labelled navigation, the current page has aria-current="page", every button has a name, the count line is a polite live region.
 */
export function Pagination({ page, pageSize, total, pageSizes = [10, 25, 50, 100], onPage, onPageSize, label = 'Pagination' }: {
  page: number; pageSize: number; total: number; pageSizes?: number[]
  onPage: (page: number) => void; onPageSize: (size: number) => void; label?: string
}) {
  const sizeId = useId()
  const pages = Math.max(1, Math.ceil(total / pageSize))
  const current = Math.min(Math.max(1, page), pages)
  const from = total === 0 ? 0 : (current - 1) * pageSize + 1
  const to = Math.min(total, current * pageSize)
  const button = 'min-w-9 rounded-md border border-line px-2.5 py-1 text-sm text-ink hover:bg-surface-2 disabled:cursor-not-allowed disabled:opacity-50'
  return (
    <div className="mt-3 flex flex-wrap items-center justify-between gap-3 text-sm text-ink">
      <div className="flex items-center gap-2">
        <label htmlFor={sizeId}>Show</label>
        <select id={sizeId} className="form-control w-auto" value={pageSize} onChange={(e) => onPageSize(Number(e.target.value))}>
          {pageSizes.map((n) => <option key={n} value={n}>{n}</option>)}
        </select>
        <span>entries</span>
      </div>
      <p role="status" aria-live="polite">{total === 0 ? 'No entries' : `Showing ${from.toLocaleString('en-US')} to ${to.toLocaleString('en-US')} of ${total.toLocaleString('en-US')} entries`}</p>
      <nav aria-label={label}>
        <ul className="flex flex-wrap items-center gap-1">
          <li><button type="button" className={button} disabled={current <= 1} onClick={() => onPage(current - 1)} aria-label="Previous page">Previous</button></li>
          {pageButtons(current, pages).map((p, i) => (
            <li key={`${p}-${i}`}>
              {p === '…' ? <span className="px-2" aria-hidden="true">…</span> : (
                <button type="button" className={`${button} ${p === current ? 'border-brand bg-brand-soft font-semibold text-brand-ink' : ''}`} aria-current={p === current ? 'page' : undefined} aria-label={`Page ${p}`} onClick={() => onPage(p)}>{p}</button>
              )}
            </li>
          ))}
          <li><button type="button" className={button} disabled={current >= pages} onClick={() => onPage(current + 1)} aria-label="Next page">Next</button></li>
        </ul>
      </nav>
    </div>
  )
}
