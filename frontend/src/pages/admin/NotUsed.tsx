import { Link } from 'react-router-dom'
import { PageHeader } from '@/components/admin'

/**
 * LEGACY: AdminPages/access_rules.aspx (menu "Access Rule Mgmt", 2) and access_rule_summary.aspx (menu "Access Rule Summary", 3) are the ASP.NET "Website Administration" pages: they read and wrote the
 * URL authorization rules (allow / deny a role or a user per folder) of web.config. The new system has no such rules - what a person may open is decided by the token and the menu / report flags of the
 * role - so the pages are not ported; the menu entries open this page instead of a dead link.
 */
export default function NotUsed({ title }: { title: string }) {
  return (
    <div>
      <PageHeader title={title} subtitle="Role Mgmt" />
      <div className="card max-w-2xl space-y-3 p-5">
        <p className="font-semibold">This page is not used in the new system.</p>
        <p>
          In the old website this page edited the folder access rules of the web site (allow or deny a role or a user for a folder). The new system does not use such rules: what a person can open is decided by
          the role they have and the menu and report flags of that role.
        </p>
        <p>To change what a role can open, use:</p>
        <ul className="list-disc space-y-1 pl-6">
          <li><Link to="/admin/role-web-menus" className="text-brand-ink underline hover:no-underline">Role Web Menu</Link> - the menus of a role and what it may do in each (view, create, update, delete);</li>
          <li><Link to="/admin/role-web-reports" className="text-brand-ink underline hover:no-underline">Role Web Report</Link> - the reports of a role;</li>
          <li><Link to="/admin/user-role-assignment" className="text-brand-ink underline hover:no-underline">User Roles</Link> - which role a user has in which company.</li>
        </ul>
      </div>
    </div>
  )
}
