import { useState } from 'react'
import { NavLink, useLocation } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import AppShell, { type NavItem, type RailEntry } from './AppShell'
import { adminApi } from '@/lib/api'
import { menuIcons, portedRoutes, type MenuNode } from '@/lib/menus'
import { useSuperAdmin } from '@/lib/superAdmin'

const baseItems: NavItem[] = [{ to: '/admin/home', label: 'Home', icon: 'bi-house-door', end: true }]
const auditLogsItem: NavItem = { to: '/admin/audit-logs', label: 'Audit Logs', icon: 'bi-journal-text' }
const footer: NavItem[] = [
  { to: '/admin/change-password', label: 'Change Password', icon: 'bi-key' },
]

/** The icon of a menu group, by the name in the catalogue (tbl_WebMenu, ParentId 0). */
export const parentIcons: Record<string, string> = {
  'Role Mgmt': 'bi-shield-lock',
  'Access Report': 'bi-unlock',
  'User Control': 'bi-people',
  'Others': 'bi-three-dots',
  'Employee Mgmt': 'bi-person-vcard',
  'Salary Sheet': 'bi-file-earmark-spreadsheet',
  'Role Management': 'bi-shield-lock',
  'User Management': 'bi-people',
  'PF Management': 'bi-piggy-bank',
  'Salary Components': 'bi-cash-coin',
  'Deduction Components': 'bi-dash-circle',
  'Component Mgmt': 'bi-sliders',
  'Employee Management': 'bi-person-vcard',
}

function Group({ node }: { node: MenuNode }) {
  const { pathname } = useLocation()
  const isActive = node.children.some((c) => portedRoutes[c.menuId] === pathname)
  const [open, setOpen] = useState(isActive)
  return (
    <li>
      <button
        type="button"
        onClick={() => setOpen((o) => !o)}
        aria-expanded={open}
        className={`flex w-full items-center gap-3 rounded-lg px-3 py-2 text-left text-sm transition hover:bg-surface-2 ${isActive ? 'font-semibold text-brand-ink' : 'text-ink'}`}
      >
        <i className={`bi ${parentIcons[node.menuName ?? ''] ?? 'bi-folder2-open'}`} aria-hidden />
        <span className="flex-1">{node.menuName}</span>
        <i className={`bi bi-chevron-down text-xs transition ${open ? 'rotate-180' : ''}`} aria-hidden />
      </button>
      {open && (
        <ul className="mt-1 ml-4 space-y-0.5 border-l border-line-soft pl-2">
          {node.children.map((c) => {
            const to = portedRoutes[c.menuId]
            const icon = menuIcons[c.menuId] ?? 'bi-dot'
            return (
              <li key={c.menuId}>
                {to ? (
                  <NavLink to={to} className={({ isActive: a }) => `flex items-center gap-2 rounded-md px-2 py-1.5 text-sm ${a ? 'bg-brand-soft font-semibold text-brand-ink' : 'text-ink hover:bg-surface-2'}`}>
                    <i className={`bi ${icon}`} aria-hidden /> {c.menuName}
                  </NavLink>
                ) : (
                  <span className="flex items-center gap-2 px-2 py-1.5 text-sm text-muted" title="Page not migrated to React yet">
                    <i className={`bi ${icon}`} aria-hidden /> {c.menuName}
                  </span>
                )}
              </li>
            )
          })}
        </ul>
      )}
    </li>
  )
}

/**
 * The sidebar tree comes from GET /api/admin/menu (the Active rows of the admin's role, ParentId 0 = menu, children = items) —
 * LEGACY Employer.aspx GetSQLMenu. Only the pages that exist in React are linked (portedRoutes); the rest stay visible but muted.
 */
export default function AdminLayout() {
  const { data: tree = [] } = useQuery({
    queryKey: ['admin-menu'],
    queryFn: async () => (await adminApi.get<MenuNode[]>('/api/admin/menu')).data,
    staleTime: 5 * 60_000,
  })
  // audit logging L6: "Audit Logs" is not in the role's menu catalogue; it is shown only to a super admin (active TT_SuperAdmin row)
  const { superAdmin } = useSuperAdmin()
  const items: NavItem[] = superAdmin ? [...baseItems, auditLogsItem] : baseItems
  // the collapsed menu: the Home icon, then ONE icon per menu group (a click opens the pages of the group that exist in React)
  const rail: RailEntry[] = [
    ...items,
    ...tree.map((n): RailEntry | null => {
      const children = n.children.filter((c) => portedRoutes[c.menuId]).map((c): NavItem => ({ to: portedRoutes[c.menuId], label: c.menuName ?? '', icon: menuIcons[c.menuId] ?? 'bi-dot' }))
      return children.length ? { group: n.menuName ?? '', icon: parentIcons[n.menuName ?? ''] ?? 'bi-folder2-open', children } : null
    }).filter((e): e is RailEntry => e !== null),
  ]
  return (
    <AppShell
      area="admin"
      rail={rail}
      items={items}
      footerItems={footer}
      extra={tree.length > 0 && <ul className="mt-1 space-y-1">{tree.map((n) => <Group key={n.menuId} node={n} />)}</ul>}
    />
  )
}
