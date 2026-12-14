import { useState, type ReactNode } from 'react'
import { Navigate } from 'react-router-dom'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { adminApi, errorMessage } from '@/lib/api'
import { useSuperAdmin } from '@/lib/superAdmin'
import { DataTable, PageHeader, Pagination } from '@/components/admin'
import { BusyLabel, Field, SkeletonTable } from '@/components/ui'

const BASE = '/api/admin/activity-log'

interface Entry {
  id: number; occurredAt: string; category: string; action: string; outcome: string; userName: string | null; userType: string | null; companyCode: string | null
  targetType: string | null; targetId: string | null; details: string | null; ipAddress: string | null; userAgent: string | null; correlationId: string | null
}
interface Page { total: number; page: number; pageSize: number; from: string; to: string; items: Entry[] }
interface Filters { categories: string[]; outcomes: string[]; userTypes: string[]; actions: string[]; retainDays: number; maxPageSize: number }

type Search = { from: string; to: string; category: string; action: string; outcome: string; userType: string; user: string; company: string; ip: string; correlationId: string; text: string }

const zone = 'Asia/Dhaka'
const day = (d: Date) => new Intl.DateTimeFormat('en-CA', { timeZone: zone }).format(d)        // yyyy-MM-dd in Bangladesh time
const when = new Intl.DateTimeFormat('en-GB', { timeZone: zone, day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: true })
const fresh = (): Search => {
  const today = new Date()
  return { from: day(new Date(today.getTime() - 6 * 86_400_000)), to: day(today), category: '', action: '', outcome: '', userType: '', user: '', company: '', ip: '', correlationId: '', text: '' }
}

// the outcome is said in words; the colour only repeats it (WCAG 1.4.1)
const outcomeStyle: Record<string, string> = {
  Success: 'border-emerald-300 bg-emerald-50 text-emerald-800 dark:border-emerald-900 dark:bg-emerald-950/40 dark:text-emerald-300',
  Failure: 'border-red-300 bg-red-50 text-red-800 dark:border-red-900 dark:bg-red-950/40 dark:text-red-300',
  Denied: 'border-amber-300 bg-amber-50 text-amber-900 dark:border-amber-900 dark:bg-amber-950/40 dark:text-amber-300',
}
const outcomeIcon: Record<string, string> = { Success: 'bi-check-circle', Failure: 'bi-x-circle', Denied: 'bi-slash-circle' }

/** Only a super admin sees the page; anyone else goes to the no-privilege page (the API refuses them anyway). */
export function RequireSuperAdmin({ children }: { children: ReactNode }) {
  const { superAdmin, loading } = useSuperAdmin()
  if (loading) return <SkeletonTable cols={6} rows={6} label="Checking access…" />
  return superAdmin ? <>{children}</> : <Navigate to="/admin/no-privilege" replace />
}

/**
 * Audit logging L6: "Audit Logs" — the activity log of the whole system (sign-ins, security events, admin data changes …), for super admins only.
 * New page, no legacy counterpart (NOT the legacy "Change Report" at /admin/audit-log). GET /api/admin/activity-log.
 */
export default function AuditLogs() {
  const [draft, setDraft] = useState<Search>(fresh)
  const [search, setSearch] = useState<Search>(draft)
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(50)
  const [open, setOpen] = useState<number | null>(null)

  const filters = useQuery({ queryKey: ['activity-filters'], queryFn: async () => (await adminApi.get<Filters>(`${BASE}/filters`)).data, staleTime: 5 * 60_000 })
  const result = useQuery({
    queryKey: ['activity-log', search, page, pageSize],
    queryFn: async () => (await adminApi.get<Page>(BASE, { params: { ...Object.fromEntries(Object.entries(search).filter(([, v]) => v.trim() !== '')), page, pageSize } })).data,
    placeholderData: keepPreviousData,
    retry: false,
  })

  const set = (k: keyof Search) => (e: { target: { value: string } }) => setDraft({ ...draft, [k]: e.target.value })
  const run = (s: Search) => { setSearch(s); setPage(1); setOpen(null) }
  const sameRequest = (id: string) => { const s = { ...fresh(), from: draft.from, to: draft.to, correlationId: id }; setDraft(s); run(s) }
  const data = result.data
  const f = filters.data

  const select = (id: string, label: string, k: keyof Search, options: string[] = []) => (
    <Field label={label} htmlFor={id}>
      <select id={id} className="form-control" value={draft[k]} onChange={set(k)}>
        <option value="">All</option>
        {options.map((o) => <option key={o} value={o}>{o}</option>)}
      </select>
    </Field>
  )
  const text = (id: string, label: string, k: keyof Search, placeholder: string) => (
    <Field label={label} htmlFor={id}>
      <input id={id} className="form-control" value={draft[k]} onChange={set(k)} placeholder={placeholder} autoComplete="off" />
    </Field>
  )

  return (
    <div>
      <PageHeader title="Audit Logs" subtitle="Super admin" />
      <p className="mb-4 text-sm text-muted">
        Who did what and when: sign-ins, security events and every admin change. Times are Bangladesh time. Entries are kept for {f?.retainDays ?? 365} days.
        Passwords, OTP codes, amounts and message texts are never logged.
      </p>

      <form onSubmit={(e) => { e.preventDefault(); run(draft) }} className="card mb-5 grid gap-x-4 p-4 sm:grid-cols-2 lg:grid-cols-4" aria-label="Search the audit log">
        <Field label="From" htmlFor="alg-from"><input id="alg-from" type="date" className="form-control" value={draft.from} onChange={set('from')} placeholder="YYYY-MM-DD" max={draft.to || undefined} /></Field>
        <Field label="To" htmlFor="alg-to"><input id="alg-to" type="date" className="form-control" value={draft.to} onChange={set('to')} placeholder="YYYY-MM-DD" min={draft.from || undefined} /></Field>
        {select('alg-category', 'Category', 'category', f?.categories)}
        {select('alg-outcome', 'Outcome', 'outcome', f?.outcomes)}
        {select('alg-action', 'Action', 'action', f?.actions)}
        {select('alg-usertype', 'User type', 'userType', f?.userTypes)}
        {text('alg-user', 'User', 'user', 'User name contains')}
        {text('alg-company', 'Company code', 'company', 'e.g. NSN')}
        {text('alg-ip', 'IP address', 'ip', 'IP contains')}
        {text('alg-cid', 'Request id', 'correlationId', '12-character id')}
        <div className="sm:col-span-2">{text('alg-text', 'Text', 'text', 'Search action, target, details or user')}</div>
        <div className="flex flex-wrap items-end gap-2 pb-4 sm:col-span-2 lg:col-span-4">
          <button className="btn-report" aria-busy={result.isFetching || undefined} disabled={result.isFetching}>
            <BusyLabel busy={result.isFetching}><i className="bi bi-search" aria-hidden="true" /> Search</BusyLabel>
          </button>
          <button type="button" className="btn-reset" onClick={() => { const s = fresh(); setDraft(s); run(s) }}><i className="bi bi-arrow-counterclockwise" aria-hidden="true" /> Reset</button>
        </div>
      </form>

      {result.error && <div className="alert-danger mb-4" role="alert">{errorMessage(result.error, 'Could not load the audit log.')}</div>}
      {result.isLoading && <SkeletonTable cols={7} rows={8} label="Loading the audit log…" />}

      {data && (
        <>
          <DataTable caption={`Audit log entries from ${data.from} to ${data.to}`} head={['Time', 'User', 'Action', 'Outcome', 'Target', 'Details', '']} empty={data.items.length === 0 ? 'No entries match the search.' : undefined}>
            {data.items.map((e) => (
              <FragmentRow key={e.id} entry={e} open={open === e.id} onToggle={() => setOpen(open === e.id ? null : e.id)} onSameRequest={sameRequest} />
            ))}
          </DataTable>
          <Pagination page={page} pageSize={pageSize} total={data.total} pageSizes={[25, 50, 100, f?.maxPageSize ?? 200]} label="Audit log pages"
            onPage={(p) => { setPage(p); setOpen(null) }} onPageSize={(s) => { setPageSize(s); setPage(1); setOpen(null) }} />
        </>
      )}
    </div>
  )
}

function FragmentRow({ entry: e, open, onToggle, onSameRequest }: { entry: Entry; open: boolean; onToggle: () => void; onSameRequest: (id: string) => void }) {
  const detailsId = `alg-row-${e.id}`
  return (
    <>
      <tr>
        <td className="whitespace-nowrap">{when.format(new Date(e.occurredAt))}</td>
        <td>
          <span className="font-medium">{e.userName ?? '—'}</span>
          <span className="block text-xs text-muted">{[e.userType, e.companyCode].filter(Boolean).join(' · ') || '—'}</span>
        </td>
        <td>
          <span className="font-medium break-all">{e.action}</span>
          <span className="block text-xs text-muted">{e.category}</span>
        </td>
        <td>
          <span className={`inline-flex items-center gap-1 rounded-full border px-2 py-0.5 text-xs font-semibold ${outcomeStyle[e.outcome] ?? 'border-line text-ink'}`}>
            <i className={`bi ${outcomeIcon[e.outcome] ?? 'bi-dot'}`} aria-hidden="true" />{e.outcome}
          </span>
        </td>
        <td className="break-all">{e.targetId ?? e.targetType ?? '—'}</td>
        <td className="max-w-md break-words">{e.details ?? '—'}</td>
        <td className="whitespace-nowrap">
          <button type="button" className="btn-outline compact px-2" aria-expanded={open} aria-controls={open ? detailsId : undefined} onClick={onToggle}>
            <i className={`bi ${open ? 'bi-chevron-up' : 'bi-chevron-down'}`} aria-hidden="true" /> {open ? 'Less' : 'More'}<span className="sr-only"> about entry {e.id}</span>
          </button>
        </td>
      </tr>
      {open && (
        <tr id={detailsId}>
          <td colSpan={7} className="bg-surface-2">
            <dl className="grid gap-x-6 gap-y-1 text-sm sm:grid-cols-[max-content_1fr]">
              <dt className="font-semibold">IP address</dt><dd className="break-all">{e.ipAddress ?? '—'}</dd>
              <dt className="font-semibold">Browser</dt><dd className="break-all">{e.userAgent ?? '—'}</dd>
              <dt className="font-semibold">Target type</dt><dd>{e.targetType ?? '—'}</dd>
              <dt className="font-semibold">Request id</dt>
              <dd className="flex flex-wrap items-center gap-2">
                <span className="font-mono">{e.correlationId ?? '—'}</span>
                {e.correlationId && <button type="button" className="btn-outline compact px-2" onClick={() => onSameRequest(e.correlationId!)}>Show this request only</button>}
              </dd>
              <dt className="font-semibold">Entry</dt><dd>#{e.id}</dd>
            </dl>
          </td>
        </tr>
      )}
    </>
  )
}
