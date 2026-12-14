import { useAdminAuth } from '@/store/auth'

/** Menu ids of tbl_WebMenu (BCSHRS.Security.WebEventValue / Laravel LegacyMenuId). */
export const MenuId = {
  AccessRuleMgmt: 2,
  AccessRuleSummary: 3,
  RoleManagement: 4,
  UserRoles: 5,
  WebEvent: 6,
  RoleWebEvent: 7,
  WebMenu: 8,
  RoleWebMenu: 9,
  PayrollReportAccess: 11,
  MonthlyPayrollReportAccess: 12,
  Users: 14,
  AddUser: 15,
  UsersByName: 16,
  UsersByRole: 17,
  ActiveUsers: 18,
  OnlineUsers: 19,
  LockedUsers: 20,
  UsersByCompany: 21,
  AddCompany: 23,
  UploadHeader: 24,
  InvalidCredentialReport: 25,
  CreateSuperAdmin: 26,
  EmployeeBasicInfo: 28,
  EmployeeJobInfo: 29,
  ChangeReport: 30,
  UploadExcel: 31,
  PayrollHistory: 48,
  SalarySheet: 33,
  CostAnalysisReport: 34,
  SalaryComponentGroup: 36,
  SalaryCompGrouping: 37,
  DeductionGroup: 38,
  DeductionCompGrouping: 39,
  InstantMessage: 41,
  CreatePfYear: 49,
  UploadPfData: 50,
  PfYearMenu: 51,
  PfBalanceUploadMenu: 52,
  ProfitUpload: 53,
  Section50Mapping: 40,
} as const

/**
 * MenuId -> React route, for the pages that exist in React (Laravel: LegacyMenuUrl::PORTED). A menu row without an entry here
 * is shown in the sidebar but not linked until its page is migrated.
 */
export const portedRoutes: Record<number, string> = {
  [MenuId.AccessRuleMgmt]: '/admin/access-rules',
  [MenuId.AccessRuleSummary]: '/admin/access-rule-summary',
  [MenuId.RoleManagement]: '/admin/roles',
  [MenuId.UserRoles]: '/admin/user-role-assignment',
  [MenuId.WebEvent]: '/admin/web-events',
  [MenuId.RoleWebEvent]: '/admin/role-web-reports',
  [MenuId.Users]: '/admin/users/by-name',
  [MenuId.UsersByName]: '/admin/users/by-name',
  [MenuId.ActiveUsers]: '/admin/users/active',
  [MenuId.OnlineUsers]: '/admin/users/online',
  [MenuId.LockedUsers]: '/admin/users/locked',
  [MenuId.AddUser]: '/admin/users',
  [MenuId.UsersByRole]: '/admin/users/by-role',
  [MenuId.UsersByCompany]: '/admin/users/by-company',
  [MenuId.WebMenu]: '/admin/menu-catalogue',
  [MenuId.RoleWebMenu]: '/admin/role-web-menus',
  [MenuId.AddCompany]: '/admin/companies',
  [MenuId.PayrollReportAccess]: '/admin/payroll-report-access',
  [MenuId.MonthlyPayrollReportAccess]: '/admin/monthly-payroll-report-access',
  [MenuId.UploadHeader]: '/admin/upload-header',
  [MenuId.InvalidCredentialReport]: '/admin/invalid-credentials',
  [MenuId.CreateSuperAdmin]: '/admin/super-admin',
  [MenuId.EmployeeBasicInfo]: '/admin/employee-basic-info',
  [MenuId.EmployeeJobInfo]: '/admin/job-info',
  [MenuId.ChangeReport]: '/admin/audit-log',
  [MenuId.UploadExcel]: '/admin/upload-excel',
  [MenuId.PayrollHistory]: '/admin/payroll-history',
  [MenuId.SalarySheet]: '/admin/salary-sheet',
  [MenuId.CostAnalysisReport]: '/admin/cost-analysis',
  [MenuId.SalaryComponentGroup]: '/admin/salary-component-groups',
  [MenuId.SalaryCompGrouping]: '/admin/salary-component-sorting',
  [MenuId.DeductionGroup]: '/admin/deduction-component-groups',
  [MenuId.DeductionCompGrouping]: '/admin/deduction-component-sorting',
  [MenuId.InstantMessage]: '/admin/instant-message',
  [MenuId.CreatePfYear]: '/admin/pf-year',
  [MenuId.PfYearMenu]: '/admin/pf-year',
  [MenuId.UploadPfData]: '/admin/pf-balance-upload',
  [MenuId.PfBalanceUploadMenu]: '/admin/pf-balance-upload',
  [MenuId.ProfitUpload]: '/admin/profit-upload',
  [MenuId.Section50Mapping]: '/admin/section50-mapping',
}

export const menuIcons: Record<number, string> = {
  [MenuId.RoleManagement]: 'bi-shield-check',
  [MenuId.UserRoles]: 'bi-person-check',
  [MenuId.WebEvent]: 'bi-calendar2-event',
  [MenuId.RoleWebEvent]: 'bi-key',
  [MenuId.WebMenu]: 'bi-list-nested',
  [MenuId.RoleWebMenu]: 'bi-diagram-2',
  [MenuId.PayrollReportAccess]: 'bi-unlock',
  [MenuId.MonthlyPayrollReportAccess]: 'bi-calendar-month',
  [MenuId.Users]: 'bi-people',
  [MenuId.AddUser]: 'bi-person-badge',
  [MenuId.UsersByRole]: 'bi-person-gear',
  [MenuId.UsersByCompany]: 'bi-buildings',
  [MenuId.AddCompany]: 'bi-building',
  [MenuId.UploadHeader]: 'bi-image',
  [MenuId.InvalidCredentialReport]: 'bi-exclamation-triangle',
  [MenuId.CreateSuperAdmin]: 'bi-shield-lock',
  [MenuId.EmployeeBasicInfo]: 'bi-person-vcard',
  [MenuId.EmployeeJobInfo]: 'bi-briefcase',
  [MenuId.ChangeReport]: 'bi-clock-history',
  [MenuId.UploadExcel]: 'bi-file-earmark-arrow-up',
  [MenuId.PayrollHistory]: 'bi-clock',
  [MenuId.SalarySheet]: 'bi-file-earmark-spreadsheet',
  [MenuId.CostAnalysisReport]: 'bi-graph-up',
  [MenuId.SalaryComponentGroup]: 'bi-cash-stack',
  [MenuId.SalaryCompGrouping]: 'bi-sort-numeric-down',
  [MenuId.DeductionGroup]: 'bi-dash-square',
  [MenuId.DeductionCompGrouping]: 'bi-sort-numeric-up',
  [MenuId.InstantMessage]: 'bi-chat-left-text',
  [2]: 'bi-shield-plus',                 // Access Rule Mgmt
  [3]: 'bi-card-checklist',              // Access Rule Summary
  [16]: 'bi-person-lines-fill',          // Users by Name
  [18]: 'bi-person-check-fill',          // Active Users
  [19]: 'bi-wifi',                       // Online Users
  [20]: 'bi-person-lock',                // Locked Out Users
  [42]: 'bi-journal-text',               // Create GL
  [43]: 'bi-file-earmark-bar-graph',     // Salary Sheet Historical
  [44]: 'bi-people',                     // Employee Mapping
  [45]: 'bi-bar-chart-steps',            // Variance Comp. Group
  [46]: 'bi-bar-chart-line',             // Variance Comp Mapping
  [49]: 'bi-calendar-plus',              // Create PF Year
  [50]: 'bi-cloud-upload',               // Upload PF Data
  [51]: 'bi-calendar-range',             // PF Year
  [52]: 'bi-piggy-bank',                 // PF Balance Upload
  [53]: 'bi-cash-coin',                  // Profit Upload
  [MenuId.Section50Mapping]: 'bi-diagram-3',
}

/** The logged-in admin's flags for one menu (from /api/admin/auth/me). Read = Active. The API checks again on every call. */
export function useMenuPermission(menuId: number) {
  const menus = useAdminAuth((s) => s.menus)
  const m = menus.find((x) => x.menuId === menuId)
  return { read: !!m?.active, create: !!m?.canCreate, update: !!m?.canUpdate, delete: !!m?.canDelete }
}

export interface MenuNode { menuId: number; menuName: string | null; menuLocation: string | null; children: MenuNode[] }
