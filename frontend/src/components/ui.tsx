import { Fragment, cloneElement, forwardRef, isValidElement, useState, type InputHTMLAttributes, type ReactElement, type ReactNode } from 'react'
import { useTheme } from '@/store/theme'

/** The wordmark is a picture of the name, not a heading: role="img" with the name; the single-letter spans are hidden from screen readers. */
export function BrandLogo({ className = '' }: { className?: string }) {
  return (
    <div className={`bcshrs-logo m-0 ${className}`} role="img" aria-label="BCSHRS">
      {'BCSHRS'.split('').map((c, i) => <span key={i} aria-hidden="true">{c}</span>)}
    </div>
  )
}

/** First Tab stop of every page: jumps over the header and the menu to the page content (WCAG 2.4.1). */
export function SkipLink() {
  return (
    <a href="#main-content" className="sr-only focus:not-sr-only focus:fixed focus:left-3 focus:top-3 focus:z-[100] focus:rounded-md focus:bg-brand focus:px-4 focus:py-2 focus:text-sm focus:font-medium focus:text-white">
      Skip to main content
    </a>
  )
}

export function ThemeToggle({ className = '' }: { className?: string }) {
  const { theme, toggle } = useTheme()
  return (
    <button
      type="button"
      onClick={toggle}
      aria-label={theme === 'dark' ? 'Switch to light mode' : 'Switch to dark mode'}
      className={`grid h-9 w-9 place-items-center rounded-full border border-line bg-surface text-ink transition hover:bg-surface-2 ${className}`}
    >
      <i className={`bi ${theme === 'dark' ? 'bi-sun' : 'bi-moon-stars'}`} aria-hidden="true" />
    </button>
  )
}

export function PageLoader({ label = 'LOADING' }: { label?: string }) {
  return (
    <div className="fixed inset-0 z-50 grid place-items-center bg-page/80 backdrop-blur-sm" role="status" aria-live="polite">
      <div className="flex flex-col items-center gap-4">
        <div className="h-12 w-12 animate-pulse rounded-full bg-brand/80 motion-reduce:animate-none" aria-hidden="true" />
        <span className="text-sm font-semibold tracking-[0.3em] text-brand-ink">{label}...</span>
      </div>
    </div>
  )
}

export function Spinner() {
  return <span className="inline-block h-4 w-4 animate-spin rounded-full border-2 border-current border-t-transparent motion-reduce:animate-none" aria-hidden />
}

/**
 * Label of a button that can be busy. The label stays in the button (it is the accessible name); the spinner is decorative and sits beside it.
 * Use with aria-busy on the button, so the busy state is not only a graphic.
 */
export function BusyLabel({ busy, children }: { busy?: boolean; children: ReactNode }) {
  return (
    <>
      {busy && <Spinner />}
      {children}
    </>
  )
}

/** Password field. No autoComplete default: each form sets current-password or new-password (password managers need it). */
export const PasswordInput = forwardRef<HTMLInputElement, InputHTMLAttributes<HTMLInputElement>>(function PasswordInput(props, ref) {
  const [show, setShow] = useState(false)
  return (
    <div className="relative">
      <input ref={ref} type={show ? 'text' : 'password'} className="form-control pr-10" {...props} />
      <button
        type="button"
        onClick={() => setShow((s) => !s)}
        aria-label={show ? 'Hide password' : 'Show password'}
        className="absolute inset-y-0 right-0 px-3 text-muted hover:text-ink"
      >
        <i className={`bi ${show ? 'bi-eye-slash' : 'bi-eye'}`} aria-hidden="true" />
      </button>
    </div>
  )
})

/**
 * Label + control + error. The error is tied to the control (aria-invalid + aria-describedby, WCAG 3.3.1 / 4.1.2); the control's own aria-describedby (a hint) is kept.
 * The error is read with the field: the form's summary alert announces the submit and the focus moves to the first wrong field. `announce` makes the error an alert of its own,
 * for a form that has no summary alert (WCAG 4.1.3; one alert per submit, not one per field).
 * The child must be a single element with id = htmlFor.
 */
export function Field({ label, htmlFor, error, announce, children }: { label: string; htmlFor: string; error?: string; announce?: boolean; children: ReactNode }) {
  const errorId = `${htmlFor}-error`
  // The control is the child whose id is htmlFor (other children, e.g. a password checklist, are left as they are).
  // A wrapper component (Pick, Sel, PasswordInput...) must forward aria-invalid / aria-describedby to the real input.
  const mark = (child: ReactNode) => (
    error && isValidElement(child) && (child.props as { id?: string }).id === htmlFor
      ? cloneElement(child as ReactElement<Record<string, unknown>>, { 'aria-invalid': true, 'aria-describedby': [(child.props as { 'aria-describedby'?: string })['aria-describedby'], errorId].filter(Boolean).join(' ') })
      : child
  )
  return (
    <div className="mb-4">
      <label className="form-label" htmlFor={htmlFor}>{label}</label>
      {Array.isArray(children) ? children.map((c, i) => <Fragment key={i}>{mark(c)}</Fragment>) : mark(children)}
      {error && <p id={errorId} className="field-error" role={announce ? 'alert' : undefined}>{error}</p>}
    </div>
  )
}

/** One grey block of a skeleton. Decorative: hidden from assistive technology (the wrapper announces the loading). */
export function Skeleton({ className = '' }: { className?: string }) {
  return <span className={`skeleton block ${className}`} aria-hidden="true" />
}

/** Wrapper of every skeleton: one polite "Loading" message for screen readers, the blocks are hidden from them. */
function SkeletonWrap({ label, className = '', children }: { label: string; className?: string; children: ReactNode }) {
  return (
    <div role="status" aria-busy="true" className={`skeleton-wrap ${className}`}>
      <span className="sr-only">{label}</span>
      {children}
    </div>
  )
}

/** Loading shape of a table page: a header bar and rows, in the same card as DataTable (so the page does not jump when the data arrives). */
export function SkeletonTable({ cols = 5, rows = 6, label = 'Loading…' }: { cols?: number; rows?: number; label?: string }) {
  return (
    <SkeletonWrap label={label}>
      <div className="card overflow-hidden">
        <div className="grid gap-3 bg-thead px-3 py-3" style={{ gridTemplateColumns: `repeat(${cols}, minmax(0, 1fr))` }} aria-hidden="true">
          {Array.from({ length: cols }, (_, i) => <span key={i} className="block h-3 rounded bg-white/30" />)}
        </div>
        {Array.from({ length: rows }, (_, r) => (
          <div key={r} className="grid gap-3 border-t border-line px-3 py-3" style={{ gridTemplateColumns: `repeat(${cols}, minmax(0, 1fr))` }} aria-hidden="true">
            {Array.from({ length: cols }, (_, c) => <Skeleton key={c} className={`h-4 ${c === 0 ? 'w-2/3' : 'w-full'}`} />)}
          </div>
        ))}
      </div>
    </SkeletonWrap>
  )
}

/** Loading shape of a form or a detail page: label + field pairs in the card grid. */
export function SkeletonForm({ fields = 6, label = 'Loading…' }: { fields?: number; label?: string }) {
  return (
    <SkeletonWrap label={label}>
      <div className="card grid gap-x-4 gap-y-5 p-4 sm:grid-cols-2" aria-hidden="true">
        {Array.from({ length: fields }, (_, i) => (
          <div key={i} className="space-y-2"><Skeleton className="h-3 w-1/3" /><Skeleton className="h-9 w-full" /></div>
        ))}
      </div>
    </SkeletonWrap>
  )
}

/** Loading shape of a block of text or a summary card. */
export function SkeletonCard({ lines = 4, label = 'Loading…' }: { lines?: number; label?: string }) {
  return (
    <SkeletonWrap label={label}>
      <div className="card space-y-3 p-4" aria-hidden="true">
        <Skeleton className="h-5 w-1/3" />
        {Array.from({ length: lines }, (_, i) => <Skeleton key={i} className={`h-4 ${i === lines - 1 ? 'w-2/3' : 'w-full'}`} />)}
      </div>
    </SkeletonWrap>
  )
}
