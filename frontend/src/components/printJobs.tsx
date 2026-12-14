import { useCallback, useEffect, useRef, useState } from 'react'
import { adminApi } from '@/lib/api'
import { apiMessage, printPdf } from '@/components/report'

/**
 * L9: a big scope print (more than PrintJobs:InstantMaxEmployees employees) is made on the server in the background. The print call answers 202 with the job;
 * this panel asks for the state every 2 seconds ("Preparing… 640/2488") and offers Download / Print when the file is ready (kept 1 day on the server).
 */
export type PrintJob = {
  jobId: string; kind: string; status: 'Queued' | 'Running' | 'Building' | 'Ready' | 'Failed' | 'Cancelled'
  done: number; total: number; position: number; fileName: string; bytes: number; pages: number; error?: string | null
  createdAt: string; finishedAt?: string | null; expiresAt?: string | null
}

const BASE = '/api/admin/home-reports/print-jobs'
const ACTIVE = new Set(['Queued', 'Running', 'Building'])

const KIND_TEXT: Record<string, string> = {
  payslip: 'Payslip', 'employee-details': 'Employee Details', 'investment-letter': 'Investment', 'tax-computation-yearly': 'Tax Computation (yearly)',
  'tax-computation-monthly': 'Tax Computation (monthly)', 'salary-certificate': 'Salary Certificate', 'pf-certificate': 'PF Certificate', 'cost-to-the-company': 'Cost to the Company',
}

/** The JSON body of a 202 answer that was asked for as a blob, or null when the answer is the PDF itself. */
export async function jobFromResponse(status: number, data: Blob): Promise<PrintJob | null> {
  if (status !== 202) return null
  return JSON.parse(await data.text()) as PrintJob
}

function size(bytes: number) {
  return bytes >= 1024 * 1024 ? `${(bytes / 1024 / 1024).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`
}

/** The short sentence of a state, for the screen-reader announcement (said once per change, not on every count). */
function stateText(j: PrintJob) {
  const what = KIND_TEXT[j.kind] ?? j.kind
  switch (j.status) {
    case 'Queued': return `${what}: waiting in the queue, position ${j.position}.`
    case 'Running': return `${what}: preparing ${j.total} pages.`
    case 'Building': return `${what}: building the PDF.`
    case 'Ready': return `${what}: the PDF is ready to download.`
    case 'Failed': return `${what}: ${j.error ?? 'the PDF could not be made.'}`
    default: return `${what}: cancelled.`
  }
}

/** My print jobs; `add` shows a job just started on this page at once, before the next poll. */
export function usePrintJobs() {
  const [jobs, setJobs] = useState<PrintJob[]>([])
  const [message, setMessage] = useState('')
  const load = useCallback(async () => {
    // a failed list call is not shown: the page works without it (the next print or poll tries again)
    try { setJobs((await adminApi.get<PrintJob[]>(BASE)).data) } catch { /* keep the last list */ }
  }, [])
  useEffect(() => { void load() }, [load])
  const running = jobs.some((j) => ACTIVE.has(j.status))
  useEffect(() => {
    if (!running) return
    const t = window.setInterval(() => { void load() }, 2000)
    return () => window.clearInterval(t)
  }, [running, load])
  const add = useCallback((j: PrintJob) => setJobs((all) => [j, ...all.filter((x) => x.jobId !== j.jobId)]), [])
  return { jobs, add, load, message, setMessage }
}

export function PrintJobsPanel({ jobs, load, message, setMessage }: ReturnType<typeof usePrintJobs>) {
  const [busy, setBusy] = useState('')
  const [said, setSaid] = useState('')
  const last = useRef<Record<string, string>>({})

  // announce a job only when its state changes (Queued → Running → Building → Ready), never on every count
  useEffect(() => {
    const changed = jobs.filter((j) => last.current[j.jobId] !== undefined && last.current[j.jobId] !== j.status)
    last.current = Object.fromEntries(jobs.map((j) => [j.jobId, j.status]))
    if (changed.length) setSaid(changed.map(stateText).join(' '))
  }, [jobs])

  async function download(j: PrintJob, print: boolean) {
    setBusy(j.jobId + (print ? ':print' : ':save')); setMessage('')
    try {
      const blob = (await adminApi.get<Blob>(`${BASE}/${j.jobId}/file`, { responseType: 'blob' })).data
      if (print) printPdf(blob)
      else {
        const url = URL.createObjectURL(blob)
        const a = document.createElement('a')
        a.href = url; a.download = j.fileName; a.click()
        setTimeout(() => URL.revokeObjectURL(url), 60000)
      }
    } catch (e) { setMessage(await apiMessage(e)); void load() } finally { setBusy('') }
  }

  async function remove(j: PrintJob) {
    setBusy(j.jobId + ':remove'); setMessage('')
    try { await adminApi.delete(`${BASE}/${j.jobId}`) } catch (e) { setMessage(await apiMessage(e)) } finally { setBusy(''); void load() }
  }

  if (jobs.length === 0 && !message) return <div className="sr-only" role="status" aria-live="polite">{said}</div>
  return (
    <section aria-labelledby="print-jobs-title" className="mt-4 rounded-lg border border-line p-3">
      <h3 id="print-jobs-title" className="mb-2 text-sm font-semibold text-ink">Big prints</h3>
      <p className="mb-2 text-xs text-muted">A print of many employees is made on the server, one at a time. You may leave this page; the file is kept for 1 day.</p>
      <div className="sr-only" role="status" aria-live="polite">{said}</div>
      {message && <div className="alert-danger mb-2" role="alert">{message}</div>}
      <ul className="flex flex-col gap-2">
        {jobs.map((j) => {
          const what = KIND_TEXT[j.kind] ?? j.kind
          const pid = `pj-${j.jobId}`
          return (
            <li key={j.jobId} className="flex flex-wrap items-center gap-x-3 gap-y-2 text-sm text-ink">
              <span className="font-medium">{what}</span>
              {j.status === 'Queued' && <span>Waiting in queue (position {j.position})…</span>}
              {j.status === 'Running' && (
                <>
                  <label htmlFor={pid}>Preparing… {j.done}/{j.total}</label>
                  <progress id={pid} className="h-2 w-40" max={j.total} value={j.done} />
                </>
              )}
              {j.status === 'Building' && <span>Building the PDF…</span>}
              {j.status === 'Ready' && (
                <>
                  <span>{j.pages} pages, {size(j.bytes)}{j.expiresAt ? `, kept until ${new Date(j.expiresAt).toLocaleString()}` : ''}</span>
                  <button type="button" className="btn-report" disabled={!!busy} aria-busy={busy === j.jobId + ':save' || undefined} onClick={() => download(j, false)}>Download</button>
                  <button type="button" className="btn-report" disabled={!!busy} aria-busy={busy === j.jobId + ':print' || undefined} onClick={() => download(j, true)}>Print</button>
                </>
              )}
              {j.status === 'Failed' && <span className="text-red-800 dark:text-red-300">{j.error ?? 'The PDF could not be made. Please try again.'}</span>}
              <button type="button" className="btn-report" disabled={!!busy} onClick={() => remove(j)} aria-label={`${ACTIVE.has(j.status) ? 'Cancel' : 'Remove'} the ${what} print`}>
                {ACTIVE.has(j.status) ? 'Cancel' : 'Remove'}
              </button>
            </li>
          )
        })}
      </ul>
    </section>
  )
}
