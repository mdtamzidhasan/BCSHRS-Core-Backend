import { createBrowserRouter, Navigate, RouterProvider } from 'react-router-dom'
import PublicLayout from '@/layouts/PublicLayout'
import MemberLayout from '@/layouts/MemberLayout'
import AdminLayout from '@/layouts/AdminLayout'
import ProtectedRoute from '@/components/ProtectedRoute'
import LoginFlow from '@/pages/auth/LoginFlow'
import Register from '@/pages/auth/Register'
import ForgotPassword from '@/pages/auth/ForgotPassword'
import ResetPassword from '@/pages/auth/ResetPassword'
import VerifyEmail from '@/pages/auth/VerifyEmail'
import MemberDashboard from '@/pages/member/Dashboard'
import MemberChangePassword from '@/pages/member/ChangePassword'
import MemberContact from '@/pages/member/Contact'
import AddMobile from '@/pages/member/AddMobile'
import ChangeUserName from '@/pages/member/ChangeUserName'
import AdminHome from '@/pages/admin/Home'
import NoPrivilege from '@/pages/admin/NoPrivilege'
import Roles from '@/pages/admin/Roles'
import { ActiveUsers, LockedUsers, OnlineUsers, UsersByName } from '@/pages/admin/UserLists'
import NotUsed from '@/pages/admin/NotUsed'
import Users from '@/pages/admin/Users'
import UserEdit from '@/pages/admin/UserEdit'
import UserRoleAssignment from '@/pages/admin/UserRoleAssignment'
import WebEvents from '@/pages/admin/WebEvents'
import RoleWebReports from '@/pages/admin/RoleWebReports'
import CreateUser from '@/pages/admin/CreateUser'
import SuperAdminPage from '@/pages/admin/SuperAdmin'
import { MonthlyReportAccess, PayrollReportAccess } from '@/pages/admin/ReportAccess'
import UploadHeader from '@/pages/admin/UploadHeader'
import InvalidCredentials from '@/pages/admin/InvalidCredentials'
import { EmployeeForm, EmployeeList } from '@/pages/admin/EmployeeBasicInfo'
import LookupMaster from '@/pages/admin/LookupMaster'
import JobInfo from '@/pages/admin/JobInfo'
import SalarySheetReport, { CostAnalysis } from '@/pages/admin/Reports'
import { ReportViewerTab, WorkflowTab } from '@/pages/admin/ReportTab'
import AuditLog from '@/pages/admin/AuditLog'
import AuditLogs, { RequireSuperAdmin } from '@/pages/admin/AuditLogs'
import { PayrollHistoryDetail, PayrollHistoryList } from '@/pages/admin/PayrollHistory'
import UploadExcel from '@/pages/admin/UploadExcel'
import Section50Mapping from '@/pages/admin/Section50Mapping'
import SalaryComponentGroups from '@/pages/admin/SalaryComponentGroups'
import DeductionComponentGroups from '@/pages/admin/DeductionComponentGroups'
import DeductionComponentSorting from '@/pages/admin/DeductionComponentSorting'
import DeductionComponentMapping from '@/pages/admin/DeductionComponentMapping'
import PfBalanceUpload from '@/pages/admin/PfBalanceUpload'
import ProfitUpload from '@/pages/admin/ProfitUpload'
import PfYear from '@/pages/admin/PfYear'
import InstantMessage from '@/pages/admin/InstantMessage'
import SalaryComponentSorting from '@/pages/admin/SalaryComponentSorting'
import SalaryComponentMapping from '@/pages/admin/SalaryComponentMapping'
import Companies from '@/pages/admin/Companies'
import MenuCatalogue from '@/pages/admin/MenuCatalogue'
import RoleWebMenus from '@/pages/admin/RoleWebMenus'
import { RequireMenu } from '@/components/admin'
import { MenuId } from '@/lib/menus'
import Landing from '@/pages/public/Landing'
import { About, Accessibility, Contact, Privacy, ReasonOfShare, Terms } from '@/pages/public/StaticPages'
import QuickContact from '@/pages/public/QuickContact'
import { ComingSoon } from '@/pages/public/Pages'

const router = createBrowserRouter([
  {
    element: <PublicLayout />,
    children: [
      { path: '/', element: <Landing />, handle: { wide: true } },
      { path: '/login', element: <LoginFlow area="member" /> },
      { path: '/admin/login', element: <LoginFlow area="admin" /> },
      { path: '/register', element: <Register /> },
      { path: '/forgot-password', element: <ForgotPassword /> },
      { path: '/reset-password', element: <ResetPassword /> },
      { path: '/verify-email', element: <VerifyEmail /> },
      { path: '/admin/forgot-password', element: <ForgotPassword area="admin" /> },
      { path: '/terms-and-use', element: <Terms /> },
      { path: '/privacy-statement', element: <Privacy /> },
      { path: '/reason-of-share', element: <ReasonOfShare /> },
      { path: '/about', element: <About /> },
      { path: '/contact', element: <Contact /> },
      { path: '/accessibility', element: <Accessibility /> },
      { path: '/quick-contact', element: <QuickContact /> },
    ],
  },
  {
    path: '/member',
    element: <ProtectedRoute area="member" />,
    children: [
      {
        element: <MemberLayout />,
        children: [
          { index: true, element: <Navigate to="dashboard" replace /> },
          { path: 'dashboard', element: <MemberDashboard /> },
          { path: 'change-password', element: <MemberChangePassword /> },
          { path: 'contact', element: <MemberContact /> },
          { path: 'add-mobile', element: <AddMobile /> },
          { path: 'change-username', element: <ChangeUserName /> },
          { path: '*', element: <ComingSoon title="Member page" /> },
        ],
      },
    ],
  },
  {
    path: '/admin',
    element: <ProtectedRoute area="admin" />,
    children: [
      {
        element: <AdminLayout />,
        children: [
          { index: true, element: <Navigate to="home" replace /> },
          { path: 'home', element: <AdminHome /> },
          { path: 'no-privilege', element: <NoPrivilege /> },
          { path: 'users', element: <RequireMenu menuId={MenuId.AddUser}><Users mode="all" /></RequireMenu> },
          { path: 'users/by-name', element: <RequireMenu menuId={MenuId.Users} alt={MenuId.UsersByName}><UsersByName /></RequireMenu> },
          { path: 'users/active', element: <RequireMenu menuId={MenuId.ActiveUsers}><ActiveUsers /></RequireMenu> },
          { path: 'users/online', element: <RequireMenu menuId={MenuId.OnlineUsers}><OnlineUsers /></RequireMenu> },
          { path: 'users/locked', element: <RequireMenu menuId={MenuId.LockedUsers}><LockedUsers /></RequireMenu> },
          { path: 'users/by-role', element: <RequireMenu menuId={MenuId.Users}><Users mode="by-role" /></RequireMenu> },
          { path: 'users/by-company', element: <RequireMenu menuId={MenuId.UsersByCompany}><Users mode="by-company" /></RequireMenu> },
          { path: 'users/new', element: <RequireMenu menuId={MenuId.AddUser}><CreateUser /></RequireMenu> },
          { path: 'users/:id', element: <RequireMenu menuId={MenuId.AddUser}><UserEdit /></RequireMenu> },
          { path: 'user-role-assignment', element: <RequireMenu menuId={MenuId.UserRoles}><UserRoleAssignment /></RequireMenu> },
          { path: 'web-events', element: <RequireMenu menuId={MenuId.WebEvent}><WebEvents /></RequireMenu> },
          { path: 'role-web-reports', element: <RequireMenu menuId={MenuId.RoleWebEvent}><RoleWebReports /></RequireMenu> },
          { path: 'access-rules', element: <RequireMenu menuId={MenuId.AccessRuleMgmt}><NotUsed title="Access Rule Mgmt" /></RequireMenu> },
          { path: 'access-rule-summary', element: <RequireMenu menuId={MenuId.AccessRuleSummary}><NotUsed title="Access Rule Summary" /></RequireMenu> },
          { path: 'roles', element: <RequireMenu menuId={MenuId.RoleManagement}><Roles /></RequireMenu> },
          { path: 'companies', element: <RequireMenu menuId={MenuId.AddCompany}><Companies /></RequireMenu> },
          { path: 'menu-catalogue', element: <RequireMenu menuId={MenuId.WebMenu}><MenuCatalogue /></RequireMenu> },
          { path: 'role-web-menus', element: <RequireMenu menuId={MenuId.RoleWebMenu}><RoleWebMenus /></RequireMenu> },
          { path: 'payroll-report-access', element: <RequireMenu menuId={MenuId.PayrollReportAccess}><PayrollReportAccess /></RequireMenu> },
          { path: 'monthly-payroll-report-access', element: <RequireMenu menuId={MenuId.MonthlyPayrollReportAccess}><MonthlyReportAccess /></RequireMenu> },
          { path: 'upload-header', element: <RequireMenu menuId={MenuId.UploadHeader}><UploadHeader /></RequireMenu> },
          { path: 'invalid-credentials', element: <RequireMenu menuId={MenuId.InvalidCredentialReport}><InvalidCredentials /></RequireMenu> },
          { path: 'salary-sheet', element: <RequireMenu menuId={MenuId.SalarySheet}><SalarySheetReport /></RequireMenu> },
          { path: 'cost-analysis', element: <RequireMenu menuId={MenuId.CostAnalysisReport}><CostAnalysis /></RequireMenu> },
          { path: 'payroll-history', element: <RequireMenu menuId={MenuId.PayrollHistory}><PayrollHistoryList /></RequireMenu> },
          { path: 'payroll-history/:id', element: <RequireMenu menuId={MenuId.PayrollHistory}><PayrollHistoryDetail /></RequireMenu> },
          { path: 'upload-excel', element: <RequireMenu menuId={MenuId.UploadExcel}><UploadExcel /></RequireMenu> },
          { path: 'audit-log', element: <RequireMenu menuId={MenuId.ChangeReport}><AuditLog /></RequireMenu> },
          // audit logging L6: super admins only (not a menu of the role: an active TT_SuperAdmin row)
          { path: 'audit-logs', element: <RequireSuperAdmin><AuditLogs /></RequireSuperAdmin> },
          { path: 'salary-component-groups', element: <RequireMenu menuId={MenuId.SalaryComponentGroup}><SalaryComponentGroups /></RequireMenu> },
          { path: 'deduction-component-groups', element: <RequireMenu menuId={MenuId.DeductionGroup}><DeductionComponentGroups /></RequireMenu> },
          { path: 'deduction-component-sorting', element: <RequireMenu menuId={MenuId.DeductionCompGrouping}><DeductionComponentSorting /></RequireMenu> },
          { path: 'deduction-component-mapping', element: <RequireMenu menuId={MenuId.DeductionCompGrouping}><DeductionComponentMapping /></RequireMenu> },
          { path: 'pf-balance-upload', element: <RequireMenu menuId={MenuId.UploadPfData} alt={MenuId.PfBalanceUploadMenu}><PfBalanceUpload /></RequireMenu> },
          { path: 'profit-upload', element: <RequireMenu menuId={MenuId.ProfitUpload}><ProfitUpload /></RequireMenu> },
          { path: 'pf-year', element: <RequireMenu menuId={MenuId.CreatePfYear} alt={MenuId.PfYearMenu}><PfYear /></RequireMenu> },
          { path: 'instant-message', element: <RequireMenu menuId={MenuId.InstantMessage}><InstantMessage /></RequireMenu> },
          { path: 'salary-component-sorting', element: <RequireMenu menuId={MenuId.SalaryCompGrouping}><SalaryComponentSorting /></RequireMenu> },
          { path: 'salary-component-mapping', element: <RequireMenu menuId={MenuId.SalaryCompGrouping}><SalaryComponentMapping /></RequireMenu> },
          { path: 'section50-mapping', element: <RequireMenu menuId={MenuId.Section50Mapping}><Section50Mapping /></RequireMenu> },
          { path: 'employee-basic-info', element: <RequireMenu menuId={MenuId.EmployeeBasicInfo}><EmployeeList /></RequireMenu> },
          { path: 'employee-basic-info/new', element: <RequireMenu menuId={MenuId.EmployeeBasicInfo}><EmployeeForm /></RequireMenu> },
          { path: 'employee-basic-info/:code', element: <RequireMenu menuId={MenuId.EmployeeBasicInfo}><EmployeeForm /></RequireMenu> },
          { path: 'lookup-master', element: <RequireMenu menuId={MenuId.EmployeeBasicInfo}><LookupMaster /></RequireMenu> },
          { path: 'job-info', element: <RequireMenu menuId={MenuId.EmployeeJobInfo}><JobInfo /></RequireMenu> },
          { path: 'super-admin', element: <RequireMenu menuId={MenuId.CreateSuperAdmin}><SuperAdminPage /></RequireMenu> },
          { path: 'change-password', element: <MemberChangePassword area="admin" /> },
          { path: '*', element: <ComingSoon title="Admin page" /> },
        ],
      },
    ],
  },
  // the new tab of a Salary Sheet Report button: only the report (no layout; the session is handed over by the opening tab)
  { path: '/admin/report-tab/view/:kind', element: <ReportViewerTab /> },
  { path: '/admin/report-tab/workflow/:stage', element: <WorkflowTab /> },
  { path: '*', element: <Navigate to="/" replace /> },
])

export default function App() {
  return <RouterProvider router={router} />
}
