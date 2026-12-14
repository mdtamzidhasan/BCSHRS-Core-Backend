import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { FlashBar, PageHeader, useFlash } from '@/components/admin'
import { Field, SkeletonTable, BusyLabel } from '@/components/ui'

const flags = [
  ['payslip', 'Payslip'], ['employeeDetails', 'Employee Details'], ['investmentLetter', 'Investment Letter'],
  ['taxComputationMonthly', 'Tax Computation Monthly'], ['taxComputationYearly', 'Tax Computation Yearly'], ['pfCertificate', 'PF Certificate'],
  ['salaryCertificate', 'Salary Certificate'], ['costToTheCompany', 'Cost to the company'], ['pdf', 'Extra PDF Report'], ['recognizedPf', 'Excluding Recognized PF'],
] as const
type Access = Record<(typeof flags)[number][0], boolean>

/** LEGACY: AdminPages/PayrollReportAccess.aspx (menu 11) — which member reports your own company shows. Save needs the Create flag. */
export function PayrollReportAccess() {
  const qc = useQueryClient()
  const perm = useMenuPermission(MenuId.PayrollReportAccess)
  const { flash, ok, fail } = useFlash()
  const [access, setAccess] = useState<Access | null>(null)

  const { data, isLoading } = useQuery({ queryKey: ['admin-payroll-access'], queryFn: async () => (await adminApi.get<Access>('/api/admin/payroll-report-access')).data })
  useEffect(() => { if (data) setAccess(data) }, [data])

  const save = useMutation({
    mutationFn: async () => (await adminApi.post<{ message: string }>('/api/admin/payroll-report-access', access)).data,
    onSuccess: (d) => { ok(d.message); void qc.invalidateQueries({ queryKey: ['admin-payroll-access'] }) }, onError: fail,
  })

  return (
    <div>
      <PageHeader title="Payroll Report Access" subtitle="Report Access" />
      <FlashBar flash={flash} />
      {isLoading || !access ? <SkeletonTable cols={6} rows={8} /> : (
        <form onSubmit={(e) => { e.preventDefault(); save.mutate() }} className="card max-w-xl p-5">
          <p className="mb-3 text-sm text-muted">Tick the reports members of your company can open.</p>
          <div className="grid gap-2 sm:grid-cols-2">
            {flags.map(([key, label]) => (
              <label key={key} className="flex items-center gap-2 text-sm text-ink">
                <input type="checkbox" disabled={!perm.create} checked={access[key]} onChange={(e) => setAccess({ ...access, [key]: e.target.checked })} /> {label}
              </label>
            ))}
          </div>
          {perm.create && <button aria-busy={save.isPending || undefined} className="btn-brand mt-5" disabled={save.isPending}><BusyLabel busy={save.isPending}>{'Save'}</BusyLabel></button>}
        </form>
      )}
    </div>
  )
}

interface Monthly { month: string; enableAll: boolean; noOfMonth: number }

/** LEGACY: AdminPages/MonthlyPayrollReportAccess.aspx (menu 12) — "Enable all" months, or disable from a month on; and the number of months shown. */
export function MonthlyReportAccess() {
  const qc = useQueryClient()
  const perm = useMenuPermission(MenuId.MonthlyPayrollReportAccess)
  const { flash, ok, fail } = useFlash()
  const [mode, setMode] = useState<'Enable all' | 'Disable'>('Enable all')
  const [month, setMonth] = useState('')
  const [monthNo, setMonthNo] = useState('0')

  const { data, isLoading } = useQuery({ queryKey: ['admin-monthly-access'], queryFn: async () => (await adminApi.get<Monthly>('/api/admin/monthly-payroll-report-access')).data })
  useEffect(() => { if (data) { setMode(data.enableAll ? 'Enable all' : 'Disable'); setMonth(data.month); setMonthNo(String(data.noOfMonth)) } }, [data])

  const save = useMutation({
    mutationFn: async () => (await adminApi.post<{ message: string }>('/api/admin/monthly-payroll-report-access', { monthlyAccess: mode, month, monthNo: Number(monthNo) || 0 })).data,
    onSuccess: (d) => { ok(d.message); void qc.invalidateQueries({ queryKey: ['admin-monthly-access'] }) }, onError: fail,
  })

  return (
    <div>
      <PageHeader title="Monthly Payroll Report Access" subtitle="Report Access" />
      <FlashBar flash={flash} />
      {isLoading ? <SkeletonTable /> : (
        <form onSubmit={(e) => { e.preventDefault(); save.mutate() }} className="card max-w-xl p-5">
          {/* WCAG 1.3.1: the two radios are one group with a name */}
          <fieldset className="mb-4">
            <legend className="sr-only">Monthly report access</legend>
            <div className="flex gap-6 text-sm text-ink">
              {(['Enable all', 'Disable'] as const).map((m) => (
                <label key={m} className="flex items-center gap-2"><input type="radio" name="mode" disabled={!perm.create} checked={mode === m} onChange={() => setMode(m)} /> {m === 'Disable' ? 'Disable from month' : m}</label>
              ))}
            </div>
          </fieldset>
          <Field label="Month" htmlFor="mm"><input placeholder="YYYY-MM" id="mm" type="month" className="form-control" disabled={!perm.create || mode !== 'Disable'} value={month} onChange={(e) => setMonth(e.target.value)} /></Field>
          <Field label="No of Month" htmlFor="mn"><input placeholder="No of Month" id="mn" type="number" min={0} className="form-control" disabled={!perm.create} value={monthNo} onChange={(e) => setMonthNo(e.target.value)} /></Field>
          {perm.create && <button aria-busy={save.isPending || undefined} className="btn-brand" disabled={save.isPending}><BusyLabel busy={save.isPending}>{'Save'}</BusyLabel></button>}
          <p className="mt-3 text-xs text-muted">The change shows in the member pages the next time they sign in.</p>
        </form>
      )}
    </div>
  )
}
