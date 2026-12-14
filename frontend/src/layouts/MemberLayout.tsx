import AppShell, { type NavItem } from './AppShell'

// LEGACY: EmpV4.Master — the fixed member menu
const items: NavItem[] = [
  { to: '/member/dashboard', label: 'Home', icon: 'bi-house-door', end: true },
  { to: '/member/change-password', label: 'Change Password', icon: 'bi-key' },
  { to: '/member/add-mobile', label: 'Add Mobile No.', icon: 'bi-phone' },
  { to: '/member/change-username', label: 'Change UserName', icon: 'bi-person' },
  { to: '/member/contact', label: 'Contact Us', icon: 'bi-envelope' },
]

export default function MemberLayout() {
  return <AppShell area="member" items={items} footerItems={[]} />
}
