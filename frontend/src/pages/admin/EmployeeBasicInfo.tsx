import { useMemo, useState, type ReactNode } from 'react'
import { Link, Navigate, useLocation, useNavigate, useParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { DataTable, FlashBar, PageHeader, useFlash } from '@/components/admin'
import { Modal } from '@/components/report'
import { Field, SkeletonTable, SkeletonForm, BusyLabel } from '@/components/ui'

/** One employee as GET /api/admin/employee-basic-info/employees returns it (the legacy EmployeeBasicInfo object, camelCase). */
type Employee = Record<string, string | number | boolean | null>
const BASE = '/api/admin/employee-basic-info'

const list = async <T = string[],>(path: string, params?: Record<string, string>) => (await adminApi.get<T>(`${BASE}/${path}`, { params })).data
const dateOf = (v: unknown) => (typeof v === 'string' ? v.slice(0, 10) : '')
const nullableDates = ['employeeConfirmationDate', 'employeePFMembershipDate', 'employeeSeparationDate']
const decimals = ['employeePercentOfTotal', 'employeePercentOfTotal2', 'employeePercentOfTotal3']

/**
 * The fixed lists of the legacy controller (EmployeeBasicInfoController.js). The drop-downs of the legacy form show the FIRST item (ng-selected="$first") when nothing was chosen; only Marital Status
 * and Finally settled show the LAST one. A value that is stored but not in a list stays selectable (Pick).
 */
const genders = ['Male', 'Female']
const maritalStatuses = ['Married', 'Unmarried']
const relations = ['Spouse', 'Son', 'Doughter', 'Father', 'Mother', 'Brother', 'Sister', 'Others']
const religions = ['Muslim', 'Hindu', 'Christian', 'Buddist', 'Others']
const nationalities = ['Bangladeshi']
const placeTypes = ['Dept', 'Company', 'Division', 'Branch', 'Project']
const jobStatuses = ['Active', 'Resigned', 'Not in Job', 'Terminated']
const currencies = ['BDT', 'USD', 'INR']
const taxStatuses = ['Individual', 'Association of Person', 'HUF', 'Artificial Juridical Person']
const residentialStatuses = ['Resident', 'Non-Resident']
const yesNos = ['YES', 'NO']
const grades = Array.from({ length: 12 }, (_, i) => String(i + 1).padStart(2, '0'))
const steps = Array.from({ length: 14 }, (_, i) => String(i + 1).padStart(2, '0'))

/** A new employee: what the legacy controller sets before the form opens (join date today, TIN "-", 100 %) and the item its drop-downs show. */
const blank = (): Employee => ({
  employeeJoinDate: new Date().toISOString().slice(0, 10), employeeTin: '-', employeePercentOfTotal: '100',
  employeeGender: genders[0], employeeMaritalStatus: maritalStatuses[maritalStatuses.length - 1], employeeRelegion: religions[0], employeeNationality: nationalities[0],
  employeeStatus: taxStatuses[0], employeeResidentialStatus: residentialStatuses[0], employeePlaceType: placeTypes[0], employeeJobStatus: jobStatuses[0], employeeCurrency: currencies[0],
  employeeContinueSalaryProcess: yesNos[0], employeeFinallySettled: yesNos[yesNos.length - 1], employeeGrade: grades[0], employeeGradeStep: steps[0],
  paymentThroughBank: true, salaryBreakdown: false, clearanceTaken: false, allowWebAccess: false, resetBrowsingStatus: false,
})

/**
 * validateEmployeeForm() of the legacy controller: the required fields, and the text of its "You Need to provide following field(s)." window (the line breaks and the " And " are the legacy's).
 */
/** The fields missingFieldsText asks for: marked aria-required and listed above the form (WCAG 3.3.2), the check itself is unchanged. */
const REQUIRED = new Set(['employeeCode', 'employeeName', 'employeeDOB', 'employeeDesignation', 'employeeGender', 'employeeJoinDate', 'employeeJobPlacement', 'employeeNationality'])

export function missingFieldsText(f: Employee): string | null {
  const has = (k: string) => String(f[k] ?? '').trim() !== ''
  const missing: string[] = []
  let count = 1
  if (!has('employeeCode')) { missing.push('Employee Code'); count++ }
  if (!has('employeeName')) { missing.push('Employee Name'); count++ }
  if (!has('employeeDOB')) { missing.push('Employee Date of Birth'); count++ }
  if (!has('employeeDesignation')) { missing.push('Employee Designation'); count++ }
  if (count > 4) { missing.push('<br />'); count = 0 }
  if (!has('employeeGender')) { missing.push('Employee Gender'); count++ }
  if (count > 4) { missing.push('<br />'); count = 0 }
  if (!has('employeeJoinDate')) { missing.push('Employee Join Date'); count++ }
  if (count > 4) { missing.push('<br />'); count = 0 }
  if (!has('employeeJobPlacement')) missing.push('Employee Job Placement')
  if (count > 4) { missing.push('<br />'); count = 0 }
  if (!has('employeeNationality')) missing.push('Employee Nationality')
  if (missing.length === 0) return null
  let str = ''
  for (let i = 0; i < missing.length; i++) {
    str += missing[i]
    if (i !== missing.length - 1 && missing[i] !== '<br />') str += ', '
    if (i === missing.length - 2) str += ' And '
  }
  return str
}

// ---- the list ----------------------------------------------------------------------------------------------------------------------------------
/** LEGACY: Member/EmployeeUI.aspx (menu 28) — the employees of the admin's company, search by code or name, Add / Edit. */
export function EmployeeList() {
  const perm = useMenuPermission(MenuId.EmployeeBasicInfo)
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(0)
  const { data, isLoading, error } = useEmployees()
  // WCAG 4.1.3: the save message of the form is shown here (the form used to leave 900 ms after the message, before a screen reader could read it)
  const notice = (useLocation().state as { notice?: string } | null)?.notice

  const term = search.trim().toLowerCase()
  const rows = useMemo(() => (data ?? []).filter((e) => !term || `${e.employeeCode} ${e.employeeName}`.toLowerCase().includes(term)), [data, term])
  const size = 20
  const pages = Math.max(1, Math.ceil(rows.length / size))
  const slice = rows.slice(page * size, page * size + size)

  return (
    <div>
      <PageHeader title="Employee Basic Info" subtitle="Employee" actions={
        <div className="flex gap-2">
          <Link to="/admin/lookup-master" className="btn-report">Lookup Master</Link>
          {perm.create && <Link to="/admin/employee-basic-info/new" className="btn-brand">Add Employee</Link>}
        </div>} />
      {notice && <div className="alert-success mb-4" role="status">{notice}</div>}
      <label htmlFor="ebi-search" className="form-label">Search</label>
      <input id="ebi-search" className="form-control mb-4 max-w-sm" placeholder="Search by Employee Code or Name" value={search} onChange={(e) => { setSearch(e.target.value); setPage(0) }} />
      {error ? <div className="alert-danger" role="alert">Could not load the employees.</div> : isLoading ? <SkeletonTable /> : (
        <>
          <DataTable head={['Code', 'Name', 'Designation', 'Department', 'Job Status', '']} empty={slice.length === 0 ? (term ? `No employee matches "${search}".` : 'No employees found.') : undefined}>
            {slice.map((e) => (
              <tr key={String(e.employeeCode)}>
                <td>{e.employeeCode}</td><td>{e.employeeName}</td><td>{e.employeeDesignation}</td><td>{e.employeeDepartment}</td><td>{e.employeeJobStatus}</td>
                <td><Link to={`/admin/employee-basic-info/${encodeURIComponent(String(e.employeeCode))}`} aria-label={`Edit ${e.employeeName || e.employeeCode}`} className="btn-edit compact"><i className="bi bi-pencil-square" aria-hidden="true" /> Edit</Link></td>
              </tr>
            ))}
          </DataTable>
          <div className="mt-3 flex items-center gap-3 text-sm text-muted">
            <button className="btn-report px-3 py-1" disabled={page === 0} onClick={() => setPage(page - 1)}>Previous</button>
            <span>Page {page + 1} of {pages} · {rows.length} employees</span>
            <button className="btn-report px-3 py-1" disabled={page + 1 >= pages} onClick={() => setPage(page + 1)}>Next</button>
          </div>
        </>
      )}
    </div>
  )
}

const useEmployees = () => useQuery({ queryKey: ['admin-employees'], queryFn: () => list<Employee[]>('employees') })

// ---- the form ----------------------------------------------------------------------------------------------------------------------------------
function Section({ title, children }: { title: string; children: ReactNode }) {
  return (
    <fieldset className="card mb-5 p-4">
      <legend className="-ml-1 px-2 text-sm font-bold text-brand-ink">{title}</legend>
      <div className="grid gap-x-4 sm:grid-cols-2 lg:grid-cols-4">{children}</div>
    </fieldset>
  )
}

/** A drop-down whose stored value stays selectable even when the list does not contain it. */
function Pick({ id, value, options, onChange, disabled, ...aria }: { id: string; value: string; options: string[]; onChange: (v: string) => void; disabled?: boolean; 'aria-invalid'?: boolean; 'aria-describedby'?: string; 'aria-required'?: boolean }) {
  const all = value && !options.includes(value) ? [...options, value] : options
  return (
    <select id={id} className="form-control" value={value} disabled={disabled} onChange={(e) => onChange(e.target.value)} {...aria}>
      <option value="" />
      {all.map((o) => <option key={o}>{o}</option>)}
    </select>
  )
}

/** One of the three bank-advice rows: bank -> employee branch, company branch -> company account (LEGACY EntryEmployeeBasicInfo cascades). */
function BankRow({ n, form, set, disabled }: { n: '' | '2' | '3'; form: Employee; set: (k: string, v: string | number | boolean | null) => void; disabled: boolean }) {
  const k = (name: string) => `${name}${n}`
  const bank = String(form[k('employeeBank')] ?? '')
  const companyBranch = String(form[k('employeeCompanyBranch')] ?? '')
  const { data: banks = [] } = useQuery({ queryKey: ['emp-company-banks'], queryFn: () => list('company-banks') })
  const { data: branches = [] } = useQuery({ queryKey: ['emp-bank-branches', bank], enabled: !!bank, queryFn: () => list('employee-bank-branches', { bank }) })
  const { data: coBranches = [] } = useQuery({ queryKey: ['emp-co-branches', bank], enabled: !!bank, queryFn: () => list('company-bank-branches', { bank }) })
  const { data: accounts = [] } = useQuery({ queryKey: ['emp-co-accounts', bank, companyBranch], enabled: !!bank, queryFn: () => list('company-bank-accounts', { bank, bankBranch: companyBranch }) })
  const text = (v: unknown) => String(v ?? '')

  return (
    <div className="grid gap-x-4 sm:grid-cols-2 lg:grid-cols-6">
      <Field label={`Bank ${n || 1}`} htmlFor={`bank${n}`}>
        <Pick id={`bank${n}`} value={bank} options={banks} disabled={disabled}
          onChange={(v) => { set(k('employeeBank'), v); set(k('employeeBranch'), ''); set(k('employeeCompanyBranch'), ''); set(k('employeeCompanyAccount'), '') }} />
      </Field>
      <Field label="Branch" htmlFor={`br${n}`}><Pick id={`br${n}`} value={text(form[k('employeeBranch')])} options={branches} disabled={disabled} onChange={(v) => set(k('employeeBranch'), v)} /></Field>
      <Field label="A/C No" htmlFor={`acc${n}`}><input placeholder="A/C No" id={`acc${n}`} className="form-control" disabled={disabled} value={text(form[k('employeeBankAccount')])} onChange={(e) => set(k('employeeBankAccount'), e.target.value)} /></Field>
      <Field label="Percent of Total(%)" htmlFor={`pct${n}`}><input placeholder="Percent of Total(%)" id={`pct${n}`} type="number" step="0.01" className="form-control" disabled={disabled} value={text(form[k('employeePercentOfTotal')])} onChange={(e) => set(k('employeePercentOfTotal'), e.target.value)} /></Field>
      <Field label="Company Branch" htmlFor={`cb${n}`}><Pick id={`cb${n}`} value={companyBranch} options={coBranches} disabled={disabled} onChange={(v) => { set(k('employeeCompanyBranch'), v); set(k('employeeCompanyAccount'), '') }} /></Field>
      <Field label="Company A/C No" htmlFor={`ca${n}`}><Pick id={`ca${n}`} value={text(form[k('employeeCompanyAccount')])} options={accounts} disabled={disabled} onChange={(v) => set(k('employeeCompanyAccount'), v)} /></Field>
    </div>
  )
}

/**
 * LEGACY: Member/EntryEmployeeBasicInfo.aspx — create (Save needs the Create flag) or edit (Update needs the Update flag) one employee.
 * The cascades are the legacy ones: Placement Level -> Job Placement -> Designation (-> Location, Cost Center), Bank -> Branch / Company Branch -> Account.
 * The API wants the whole legacy object, every text property included.
 */
export function EmployeeForm() {
  const { code } = useParams()
  const isNew = code === undefined
  const navigate = useNavigate()
  const qc = useQueryClient()
  const perm = useMenuPermission(MenuId.EmployeeBasicInfo)
  const { flash, fail } = useFlash()
  const { data: employees, isLoading } = useEmployees()
  const existing = employees?.find((e) => e.employeeCode === code)

  const [edits, setEdits] = useState<Employee>({})
  const [missing, setMissing] = useState<string | null>(null)
  const [start] = useState(blank)
  const base: Employee = { ...(isNew ? start : existing ?? {}), ...edits }
  const set = (k: string, v: string | number | boolean | null) => setEdits((e) => ({ ...e, [k]: v }))
  const canSave = isNew ? perm.create : perm.update

  const placeType = String(base.employeePlaceType ?? '')
  const { data: spaces = [] } = useQuery({ queryKey: ['emp-spaces', placeType], enabled: !!placeType, queryFn: () => list('job-spaces', { spaceType: placeType }) })
  const q = (key: string, path: string) => useQuery({ queryKey: [key], queryFn: () => list(path) })
  const { data: categories = [] } = q('emp-cats', 'emp-categories')
  const { data: gradeCats = [] } = q('emp-grade-cats', 'grade-categories')
  const { data: circles = [] } = q('emp-circles', 'salary-circles')
  const { data: zones = [] } = q('emp-zones', 'tax-zones')
  const { data: officeHours = [] } = q('emp-office-hours', 'office-hours')

  // a new employee: the drop-downs that load from the database show their first item (ng-selected="$first"), as in the legacy form
  const first = (k: string, items: string[]) => (isNew && !String(base[k] ?? '') && items.length > 0 ? { [k]: items[0] } : {})
  const placementDefault = isNew && !String(base.employeeJobPlacement ?? '') && spaces.length > 0 ? spaces[0] : ''
  const form: Employee = {
    ...base, ...first('employeeCategory', categories), ...first('employeeGradeCategory', gradeCats), ...first('employeeSalarayCircle', circles), ...first('employeeTaxZone', zones), ...first('employeeOfficeHour', officeHours),
    ...(placementDefault ? { employeeJobPlacement: placementDefault, employeeDepartment: (placementDefault.split('>').pop() ?? '').trim() } : {}),
  }
  const text = (k: string) => String(form[k] ?? '')
  const placement = text('employeeJobPlacement')
  const { data: desigs = [] } = useQuery({ queryKey: ['emp-desigs', placeType, placement], enabled: !!placeType && !!placement, queryFn: () => list('designations', { spaceType: placeType, jobSpace: placement }) })

  async function onDesignation(v: string) {
    set('employeeDesignation', v)
    if (!v) return
    try {
      const [loc, cost] = await Promise.all([list<{ location: string }>('location', { designation: v }), list<{ costCenter: string }>('cost-center', { designation: v })])
      const [ccCode, ...ccName] = (cost.costCenter ?? '').split(' - ')
      setEdits((e) => ({ ...e, employeeLocation: loc.location, employeeJobLocation: loc.location, employeeCostCenterCode: ccCode?.trim() ?? '', employeeCostCenterName: ccName.join(' - ').trim() }))
    } catch (e) { fail(e) }
  }

  const save = useMutation({
    mutationFn: async () => {
      const body: Employee = { ...form }
      for (const k of Object.keys(body)) if (body[k] === null || body[k] === undefined) body[k] = typeof start[k] === 'boolean' ? false : ''
      for (const k of nullableDates) body[k] = text(k) ? dateOf(text(k)) : null
      for (const k of decimals) body[k] = Number(body[k]) || 0
      body.employeeChildren = Number(body.employeeChildren) || 0
      body.employeeDOB = dateOf(form.employeeDOB); body.employeeJoinDate = dateOf(form.employeeJoinDate)
      return (await adminApi.post<{ saved: boolean }>(`${BASE}/employees`, body)).data
    },
    onSuccess: async () => { await qc.invalidateQueries({ queryKey: ['admin-employees'] }); navigate('/admin/employee-basic-info', { state: { notice: isNew ? 'Employee saved.' : 'Employee updated.' } }) },
    onError: fail,
  })

  if (!isNew && !isLoading && !existing) return <Navigate to="/admin/employee-basic-info" replace />
  if (!isNew && isLoading) return <SkeletonForm />

  const t = (k: string, label: string, opts: { type?: string; readOnly?: boolean; max?: number } = {}) => (
    <Field label={label} htmlFor={k}>
      <input placeholder={label} id={k} type={opts.type ?? 'text'} className="form-control" aria-required={REQUIRED.has(k) || undefined} maxLength={opts.max} readOnly={opts.readOnly || (k === 'employeeCode' && !isNew)} disabled={!canSave}
        value={opts.type === 'date' ? dateOf(form[k]) : text(k)} onChange={(e) => set(k, e.target.value)} />
    </Field>
  )
  const area = (k: string, label: string) => <Field label={label} htmlFor={k}><textarea placeholder={label} id={k} className="form-control" rows={2} disabled={!canSave} value={text(k)} onChange={(e) => set(k, e.target.value)} /></Field>
  const pick = (k: string, label: string, options: string[]) => <Field label={label} htmlFor={k}><Pick id={k} aria-required={REQUIRED.has(k) || undefined} value={text(k)} options={options} disabled={!canSave} onChange={(v) => set(k, v)} /></Field>
  const yesNo = (k: string, label: string) => <Field label={label} htmlFor={k}><Pick id={k} value={form[k] === true ? 'YES' : form[k] === false ? 'NO' : ''} options={['YES', 'NO']} disabled={!canSave} onChange={(v) => set(k, v === 'YES')} /></Field>

  const submit = (e: React.FormEvent) => {
    e.preventDefault()
    const lack = missingFieldsText({ ...form, employeeDOB: dateOf(form.employeeDOB), employeeJoinDate: dateOf(form.employeeJoinDate) })
    if (lack) return setMissing(lack)
    save.mutate()
  }

  return (
    <form onSubmit={submit}>
      <PageHeader title={isNew ? 'Add Employee' : `Employee ${code}`} subtitle="Employee Basic Info" actions={<Link to="/admin/employee-basic-info" className="btn-report">Back to list</Link>} />
      <FlashBar flash={flash} />
      <p className="mb-4 text-sm text-muted">Must be filled in: Employee Code, Employee Name, Gender, Date of Birth, Nationality, Job Placement, Designation and Joining Date.</p>

      <Section title="Fundaments">
        {t('employeeCode', 'Employee Code', { max: 20 })}{t('employeeName', 'Employee Name')}{pick('employeeGender', 'Gender', genders)}{t('employeeDOB', 'Date of Birth', { type: 'date' })}
        {pick('employeeMaritalStatus', 'Marital Status', maritalStatuses)}{pick('employeeRelegion', 'Religion', religions)}{pick('employeeNationality', 'Nationality', nationalities)}
        <Field label="Bangladeshi" htmlFor="isBangladeshi"><Pick id="isBangladeshi" value={text('isBangladeshi')} options={['YES', 'NO']} disabled={!canSave} onChange={(v) => set('isBangladeshi', v)} /></Field>
        {t('employeeFatherName', "Father's Name")}{t('employeeMotherName', "Mother's Name")}{t('employeeSpouseName', 'Spouse Name')}{t('employeeSpouseOcupation', 'Ocupation of Spouse')}
        <div className="sm:col-span-2">{area('employeePresentAddress', 'Present Address')}</div><div className="sm:col-span-2">{area('employeePermanentAddress', 'Permanent Address')}</div>
        {t('employeeNomineeName', 'Name of Nominee')}{pick('employeeNomineeRelation', 'Relation with Nominee', relations)}
      </Section>

      <Section title="Job Specification">
        <Field label="Place Type" htmlFor="employeePlaceType">
          <Pick id="employeePlaceType" value={placeType} options={placeTypes} disabled={!canSave} onChange={(v) => setEdits((e) => ({ ...e, employeePlaceType: v, employeeJobPlacement: '', employeeDesignation: '' }))} />
        </Field>
        <Field label="Job Placement" htmlFor="employeeJobPlacement">
          <Pick id="employeeJobPlacement" aria-required value={placement} options={spaces} disabled={!canSave}
            onChange={(v) => setEdits((e) => ({ ...e, employeeJobPlacement: v, employeeDepartment: (v.split('>').pop() ?? '').trim(), employeeDesignation: '' }))} />
        </Field>
        <Field label="Designation" htmlFor="employeeDesignation"><Pick id="employeeDesignation" aria-required value={text('employeeDesignation')} options={desigs} disabled={!canSave} onChange={(v) => void onDesignation(v)} /></Field>
        {t('employeeJobCode', 'Job Code', { max: 20 })}{t('employeeDepartment', 'Department', { readOnly: true })}{t('employeeLocation', 'Location', { readOnly: true })}{t('employeePlaceTypeCode', 'Workspace Code')}
        {pick('employeeCategory', 'Category', categories)}{pick('employeeJobStatus', 'Job Status', jobStatuses)}{pick('employeeGradeCategory', 'Grade Category', gradeCats)}
        {pick('employeeGrade', 'Grade', grades)}{pick('employeeGradeStep', 'Step', steps)}
        {t('employeeCostCenterCode', 'Cost Center Code', { readOnly: true })}{t('employeeCostCenterName', 'Cost Center', { readOnly: true })}
        {t('employeeJoinDate', 'Joining Date', { type: 'date' })}{t('employeeConfirmationDate', 'Confirmation Date', { type: 'date' })}{t('employeePFMembershipDate', 'PF Membership Date', { type: 'date' })}{t('employeeSeparationDate', 'Date of Separation', { type: 'date' })}
        {pick('employeeCurrency', 'Currency of Salary', currencies)}{pick('employeeOfficeHour', 'Office Hour Applicable', officeHours)}{pick('employeeContinueSalaryProcess', 'Continue Salary Process', yesNos)}{pick('employeeFinallySettled', 'Finally settled', yesNos)}
        {yesNo('salaryBreakdown', 'Salary Breakdown- Automatically according to the formula')}{yesNo('clearanceTaken', 'Clearance Taken')}
      </Section>

      <Section title="Taxation Issues">
        {pick('employeeSalarayCircle', 'Salary Circle', circles)}{pick('employeeTaxZone', 'Tax Zone', zones)}{t('employeeTin', 'TIN')}
        {pick('employeeStatus', 'Status', taxStatuses)}{pick('employeeResidentialStatus', 'Residential Status', residentialStatuses)}{t('employeeEmployer', 'Business/ Name of Employer (used to create TAX Returns)')}
      </Section>

      <fieldset className="card mb-5 p-4">
        <legend className="-ml-1 px-2 text-sm font-bold text-brand-ink">For Bank Advice</legend>
        <Field label="Payment Through Bank Advice" htmlFor="paymentThroughBank"><Pick id="paymentThroughBank" value={form.paymentThroughBank ? 'Yes' : 'No'} options={['Yes', 'No']} disabled={!canSave} onChange={(v) => set('paymentThroughBank', v === 'Yes')} /></Field>
        <BankRow n="" form={form} set={set} disabled={!canSave} /><BankRow n="2" form={form} set={set} disabled={!canSave} /><BankRow n="3" form={form} set={set} disabled={!canSave} />
      </fieldset>

      <Section title="Miscellaneous">
        {t('employeeMobile', 'Mobile')}{t('employeeTelOffice', 'Office Phone')}{t('employeeTelResident', 'Residence Phone')}{t('employeeEmail', 'Email', { type: 'email' })}{t('employeeWebAddress', 'Web Address')}
        {t('employeeInsurence', 'Insurance Policy')}{t('employeePlanClass', 'Plan Class')}{t('employeePlaceOfBirth', 'Place of Birth')}{t('employeeHeight', 'Height')}{t('employeeWeight', 'Weight')}
        {pick('employeeBloodGroup', 'Blood Group', ['A+', 'A-', 'B+', 'B-', 'AB+', 'AB-', 'O+', 'O-'])}{t('employeePassportNo', 'Passport No')}{t('employeeNationalId', 'National ID')}{t('employeeHighestDegree', 'Highest Degree')}
        {t('employeeChildren', 'No. of Children', { type: 'number' })}
        <div className="sm:col-span-2 lg:col-span-4">{area('employeeRemarks', 'Remarks')}</div>
      </Section>

      <button aria-busy={save.isPending || undefined} className="btn-brand" disabled={!canSave || save.isPending}><BusyLabel busy={save.isPending}>{isNew ? 'Save' : 'Update'}</BusyLabel></button>
      {missing && (
        <Modal title="You Need to provide following field(s)." onClose={() => setMissing(null)}>
          <div className="p-5" role="alert">
            <p className="mb-3 text-lg font-semibold text-ink">You Need to provide following field(s).</p>
            <p className="text-ink">{missing.split('<br />').map((line, i) => <span key={i}>{i > 0 && <br />}{line}</span>)}</p>
          </div>
          <div className="flex justify-end border-t border-line p-3"><button type="button" className="btn-brand" onClick={() => setMissing(null)}>OK</button></div>
        </Modal>
      )}
      {!canSave && <p className="mt-2 text-sm text-muted">Your role cannot {isNew ? 'create' : 'update'} employees.</p>}
    </form>
  )
}
