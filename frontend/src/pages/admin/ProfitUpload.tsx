import { PfUploadPage, type PfUploadKind } from '@/pages/admin/PfBalanceUpload'
import { MenuId } from '@/lib/menus'

/** LEGACY: PFReport/ProfitUpload.aspx (menu Profit Upload, 53): the PF balance upload page for the monthly profit allocation, with a Select Month drop-down. */
const PROFIT: PfUploadKind = { title: 'Profit Upload', path: '/api/admin/pf-profit-upload', queryKey: 'pf-profit-upload', menus: [MenuId.ProfitUpload], withMonth: true }

export default function ProfitUpload() { return <PfUploadPage kind={PROFIT} /> }
