import { useState } from 'react'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import axios from 'axios'
import { Link, useParams } from 'react-router-dom'
import { adminApi, errorMessage } from '@/lib/api'
import { DataTable, PageHeader, Pagination } from '@/components/admin'
import { SkeletonTable, SkeletonForm } from '@/components/ui'

const BASE = '/api/admin/payroll-history'

interface History {
  id: number
  companyCode: string
  compRef: string
  absMonth: number
  calYear: number
  monthNumber: number
  month: string
  timeRef: string
  payrollStatus: string
  creator: string
  creationDate: string
  remarks: string | null
  reviewerName: string | null
  reviewDate: string
  remarksByReviewer: string | null
  approverName: string | null
  approvedDate: string
  remarksByApprover: string | null
  status: boolean
}

/** A null date arrives as 0001-01-01 (DateTime.MinValue): show nothing for it. */
function date(v: string | null | undefined) {
  if (!v || v.startsWith('0001')) return ''
  const d = new Date(v)
  return Number.isNaN(d.getTime()) ? v : d.toLocaleString('en-GB', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' })
}

const statusBadge = (s: string) => {
  const tone = s === 'Approved' ? 'text-green-700 dark:text-green-400' : s === 'Reprocess' ? 'text-red-600 dark:text-red-400' : 'text-ink'
  return <span className={`font-medium ${tone}`}>{s}</span>
}

/** LEGACY: Member/PayrollHistory.aspx (menu Payroll History 48): the payroll rows of the company, oldest month first. */
interface HistoryPage { items: History[]; total: number; page: number; pageSize: number }

export function PayrollHistoryList() {
  const [page, setPage] = useState(1)
  const [size, setSize] = useState(25)
  // one page at a time (the API cuts the list; a company can have about 2000 rows); the old page stays on screen while the next one loads
  const { data, isLoading, error } = useQuery({
    queryKey: ['payroll-history', page, size], placeholderData: keepPreviousData,
    queryFn: async () => (await adminApi.get<HistoryPage>(BASE, { params: { page, pageSize: size } })).data,
  })
  const items = data?.items
  const offset = ((data?.page ?? page) - 1) * (data?.pageSize ?? size)

  return (
    <div>
      <PageHeader title="Payroll History" subtitle="Payroll" />
      {error && <div className="alert-danger mb-4" role="alert">{errorMessage(error)}</div>}
      {isLoading ? <SkeletonTable /> : (
        <DataTable nowrap head={['Details', 'SL No.', 'Year', 'Month', 'CompRef', 'TimeRef', 'Status', 'PayrollStatus', 'Creator', 'CreationDate', 'Remarks']} empty={data?.total === 0 ? 'No payroll history.' : undefined}>
          {items?.map((h, i) => (
            <tr key={h.id}>
              <td><Link to={`/admin/payroll-history/${h.id}`} className="btn-report px-3 py-1">Details<span className="sr-only"> of {h.month} {h.calYear}</span></Link></td>
              <td className="text-center">{offset + i + 1}</td>
              <td>{h.calYear}</td>
              <td>{h.month}</td>
              <td>{h.compRef}</td>
              <td>{h.timeRef}</td>
              <td>{h.status ? 'True' : 'False'}</td>
              <td>{statusBadge(h.payrollStatus)}</td>
              <td>{h.creator}</td>
              <td>{date(h.creationDate)}</td>
              <td>{h.remarks}</td>
            </tr>
          ))}
        </DataTable>
      )}
      {data && data.total > 0 && <Pagination page={data.page} pageSize={data.pageSize} total={data.total} label="Payroll history pages" onPage={setPage} onPageSize={(n) => { setSize(n); setPage(1) }} />}
    </div>
  )
}

/** LEGACY: Member/PayrollDetailHistory.aspx: every column of one payroll row. */
export function PayrollHistoryDetail() {
  const { id } = useParams()
  const { data, isLoading, error } = useQuery({
    queryKey: ['payroll-history', id], retry: false,
    queryFn: async () => (await adminApi.get<History>(`${BASE}/${id}`)).data,
  })

  // the columns of PayrollDetailHistory.aspx, in its order and with its headers
  const rows: [string, React.ReactNode][] = data ? [
    ['CalYear', data.calYear],
    ['Month', data.month],
    ['CompRef', data.compRef],
    ['TimeRef', data.timeRef],
    ['Status', data.status ? 'True' : 'False'],
    ['PayrollStatus', statusBadge(data.payrollStatus)],
    ['Creator', data.creator],
    ['CreationDate', date(data.creationDate)],
    ['Remarks', data.remarks],
    ['ReviewerName', data.reviewerName],
    ['ReviewDate', date(data.reviewDate)],
    ['RemarksByReviewer', data.remarksByReviewer],
    ['ApproverName', data.approverName],
    ['ApprovedDate', date(data.approvedDate)],
    ['RemarksByApprover', data.remarksByApprover],
  ] : []

  return (
    <div>
      <PageHeader title="Payroll Detail" subtitle="Payroll" actions={<Link to="/admin/payroll-history" className="btn-report"><i className="bi bi-arrow-left" aria-hidden="true" /> Back</Link>} />
      {error && <div className="alert-danger mb-4" role="alert">{axios.isAxiosError(error) && error.response?.status === 404 ? 'Payroll history not found.' : errorMessage(error)}</div>}
      {isLoading && <SkeletonForm fields={8} />}
      {data && (
        // WCAG 1.3.1: name / value pairs as a description list (same look)
        <dl className="card max-w-2xl divide-y divide-line">
          {rows.map(([k, v]) => (
            <div key={k} className="grid grid-cols-3 gap-3 px-4 py-2 text-sm">
              <dt className="text-muted">{k}</dt>
              <dd className="col-span-2 break-words text-ink">{v || '—'}</dd>
            </div>
          ))}
        </dl>
      )}
    </div>
  )
}
