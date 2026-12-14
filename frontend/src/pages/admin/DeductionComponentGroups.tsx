import { ComponentGroupsPage, type GroupsKind } from '@/pages/admin/SalaryComponentGroups'
import { MenuId } from '@/lib/menus'

/** LEGACY: SalaryComp/DeductionCompGroup.aspx (menu Deduction Comp Group, 38): the page of the salary groups, for the deduction components. */
const DEDUCTION: GroupsKind = { title: 'Deduction Component Group', caption: 'Deduction component groups', path: '/api/admin/deduction-component-groups', queryKey: 'deduction-component-groups', menuId: MenuId.DeductionGroup }

export default function DeductionComponentGroups() { return <ComponentGroupsPage kind={DEDUCTION} /> }
