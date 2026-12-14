import { ComponentSortingPage, type SortingKind } from '@/pages/admin/SalaryComponentSorting'
import { MenuId } from '@/lib/menus'

/** LEGACY: SalaryComp/DeductionSorting.aspx (menu Deduction Comp. Sorting and Grouping, 39): the page of the salary sorting for the 26 deductions; its first group item is "Other". */
const DEDUCTION: SortingKind = { title: 'Deduction Component Sorting and Grouping', caption: 'Deduction components', path: '/api/admin/deduction-components/sorting', queryKey: 'deduction-component-sorting', menuId: MenuId.DeductionCompGrouping, firstGroup: 'Other', saved: 'Saved Deduction Component Mapping.' }

export default function DeductionComponentSorting() { return <ComponentSortingPage kind={DEDUCTION} /> }
