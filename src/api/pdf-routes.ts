/**
 * Where the PDF of a report lives on the ASP.NET Core API. The screens still name a report by the path they always used
 * (`/member/reports/payslip`, `/admin/reports/tax-computation/yearly` ...) and by snake_case filters; this maps that pair to the
 * `.pdf` endpoint of the API, so the app shows the very same PDF as the website.
 *
 * Member: /api/member/reports/<report>.pdf?incomeYear&month&pfYear (the signed-in member's own report).
 * Admin : /api/admin/home-reports/<report>.pdf?incomeYear&month&pfYear&empCode (one employee) and
 *         /api/admin/home-reports/<report>/print.pdf?type&value (every employee of a scope, one file).
 */
export type PdfFilters = Record<string, string | undefined>;

/** The report name inside `/api/admin/home-reports/` for the report name the app uses. */
const ADMIN_REPORT: Record<string, string> = {
  payslip: 'payslip',
  'employee-details': 'employee-details',
  'investment-letter': 'investment',
  'tax-computation/yearly': 'tax-yearly',
  'tax-computation/monthly': 'tax-monthly',
  'salary-certificate': 'salary-certificate',
  'pf-certificate': 'pf-certificate',
  'cost-to-the-company': 'cost-to-the-company',
};

const query = (pairs: [string, string | undefined][]) => {
  const q = new URLSearchParams(pairs.filter((p): p is [string, string] => Boolean(p[1])));
  const s = q.toString();
  return s ? `?${s}` : '';
};

/** @param path `/member/reports/<report>` or `/admin/reports/<report>` @param print every employee of the scope in one file (admin) */
export function serverPdfPath(path: string, filters: PdfFilters, print = false): string {
  const incomeYear = filters.income_year;
  const month = filters.month;
  const pfYear = filters.pf_year;

  if (path.startsWith('/member/reports/')) {
    return `${path}.pdf${query([['incomeYear', incomeYear], ['pfYear', pfYear], ['month', month]])}`;
  }

  const report = ADMIN_REPORT[path.replace(/^\/admin\/reports\//, '')];

  if (!report) {
    throw new Error('This report has no PDF on the server.');
  }

  const base = `/admin/home-reports/${report}`;
  const period: [string, string | undefined][] = [['incomeYear', incomeYear], ['pfYear', pfYear], ['month', month]];

  return print
    ? `${base}/print.pdf${query([...period, ['type', filters.type], ['value', filters.value]])}`
    : `${base}.pdf${query([...period, ['empCode', filters.employee_code]])}`;
}

/** A published PDF of an employee ("Others Reports"): the list gives this as `pdf_url`, the file is fetched with the session. */
export const PUBLISHED_PDF = /^\/(member|admin)\/(reports|home-reports)\/pdfs\/\d+\/file$/;
