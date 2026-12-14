import HomeReports from './HomeReports'

/** Admin home: the report selection of Member/Employer.aspx (api/admin/home-reports). */
export default function AdminHome() {
  return (
    <div>
      <p className="mb-1 text-xs uppercase tracking-wide text-muted">workspace</p>
      <h1 className="mb-4 text-2xl font-semibold text-ink">Home</h1>
      <HomeReports />
    </div>
  )
}
