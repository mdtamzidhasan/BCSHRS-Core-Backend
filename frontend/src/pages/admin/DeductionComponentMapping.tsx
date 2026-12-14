import { ComponentMappingPage, type MappingKind } from '@/pages/admin/SalaryComponentMapping'
import { MenuId } from '@/lib/menus'

/** LEGACY: SalaryComp/DeductionComponentMapping.aspx (no menu of its own; the flags of menu 39): the salary mapping page for the deductions; after a save it goes back to "Other". */
const DEDUCTION: MappingKind = { title: 'Deduction Component Mapping', caption: 'Deduction components of the group', path: '/api/admin/deduction-components/mapping', queryKey: 'deduction-component-mapping', menuId: MenuId.DeductionCompGrouping, resetsGroup: true }

export default function DeductionComponentMapping() { return <ComponentMappingPage kind={DEDUCTION} /> }
