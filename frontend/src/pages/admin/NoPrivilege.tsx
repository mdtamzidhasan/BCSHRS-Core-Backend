import { Link } from 'react-router-dom'

// LEGACY: admin/no-privilege — the page a role without the menu's Active flag lands on.
export default function NoPrivilege() {
  return (
    <div className="card mx-auto max-w-lg p-8 text-center">
      <i className="bi bi-shield-exclamation text-5xl text-amber-500" aria-hidden />
      <h1 className="mt-3 mb-2 text-xl font-bold text-ink">No privilege</h1>
      <p className="mb-5 text-sm text-muted">Your role does not have access to this page. Please contact your administrator.</p>
      <Link to="/admin/home" className="btn-brand">Back to home</Link>
    </div>
  )
}
