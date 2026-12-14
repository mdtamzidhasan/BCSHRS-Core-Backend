import { Link } from 'react-router-dom'
import { BrandLogo } from '@/components/ui'

export function Welcome() {
  return (
    <div className="mx-auto max-w-2xl text-center">
      <div className="mb-4 flex justify-center text-4xl"><BrandLogo /></div>
      <p className="mb-8 text-muted">HR / Payroll / Tax — all payroll processes and the HR &amp; tax statements employers and employees need.</p>
      <div className="flex flex-wrap justify-center gap-3">
        <Link to="/login" className="btn-brand">Employee sign in</Link>
        <Link to="/admin/login" className="btn-report">Admin sign in</Link>
      </div>
    </div>
  )
}

/** Placeholder for pages that arrive in a later step (static pages, wizards, admin modules ...). */
export function ComingSoon({ title }: { title: string }) {
  return (
    <div className="card mx-auto max-w-xl p-8 text-center">
      <h1 className="mb-2 text-xl font-bold text-ink">{title}</h1>
      <p className="text-sm text-muted">This page is not migrated to React yet.</p>
    </div>
  )
}
