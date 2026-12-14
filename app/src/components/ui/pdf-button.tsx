import { useMutation } from '@tanstack/react-query';

import { serverPdfPath } from '@/api/pdf-routes';
import { downloadAndShare } from '@/lib/files';

import { Button } from './button';
import { toast } from './toast';

interface Props {
  /** The report endpoint, e.g. `/member/reports/payslip`. */
  path: string;
  /** The report's filters (income_year, month, employee_code ...). */
  params: { [key: string]: string | undefined } | object;
  /** Base of the saved file name, e.g. `payslip`. */
  fileName: string;
}

/** "Save as PDF": the PDF endpoint of the report (the same file as the website), then the share sheet. */
export function PdfButton({ path, params, fileName }: Props) {
  const download = useMutation({
    mutationFn: () => {
      const known = params as Record<string, string | undefined>;
      const stamp = [known.income_year, known.pf_year, known.month, known.employee_code].filter(Boolean).join('-');

      return downloadAndShare(serverPdfPath(path, known), `${fileName}${stamp ? `-${stamp}` : ''}.pdf`, 'application/pdf');
    },
    onError: (error) => toast.error(error instanceof Error ? error.message : 'The PDF could not be downloaded.'),
  });

  return <Button title="Save as PDF" icon="document-text-outline" variant="info" loading={download.isPending} onPress={() => download.mutate()} />;
}
