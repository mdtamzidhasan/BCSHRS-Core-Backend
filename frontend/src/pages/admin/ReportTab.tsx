import { useEffect, useState, type ReactNode } from 'react'
import { useParams } from 'react-router-dom'
import { REPORT_NAMES, receiveReportSession, type SessionResult } from '@/lib/reportTab'
import { SkeletonCard } from '@/components/ui'
import SalaryWorkflow, { type Stage } from '@/pages/admin/SalaryWorkflow'
import { ReportViewer } from '@/pages/admin/Reports'

/**
 * LEGACY: the new tab of a report button — only the report, no menu, no header, no other buttons (SalarySheetViewer.aspx and the other viewers had no master page). The session comes from the tab that
 * opened it (see lib/reportTab.ts). A tab that was reloaded or opened on its own has no session to use and says so.
 */
function ReportTabShell({ name, children }: { name?: string; children: ReactNode }) {
  const [state, setState] = useState<'waiting' | 'ready' | SessionResult>('waiting')
  useEffect(() => {
    let cancelled = false
    void receiveReportSession().then((r) => { if (!cancelled) setState(r === 'ok' ? 'ready' : r) })
    return () => { cancelled = true }
  }, [])
  // the tab's title names the report (not only "Report"), so several report tabs can be told apart
  useEffect(() => { document.title = `${name ?? 'Report'} – BCSHRS` }, [name])
  return (
    <main id="main-content" className="mx-auto w-full max-w-[1600px] p-4">
      {state === 'waiting' && <SkeletonCard lines={6} label="Loading report…" />}
      {state === 'no-opener' && (
        <div className="alert-info" role="alert">
          <h1 className="text-lg font-semibold">This report window has no session</h1>
          <p>A report window gets its session from the page that opened it, so it cannot be opened on its own. Close this tab and open the report again from the Salary Sheet Report page.</p>
        </div>
      )}
      {state === 'refused' && (
        <div className="alert-info" role="alert">
          <h1 className="text-lg font-semibold">This report window could not get a session</h1>
          <p>The page that opened this report did not give a session: it may be closed, or its sign-in has ended. Sign in again on the first page and open the report again from the Salary Sheet Report page.</p>
        </div>
      )}
      {state === 'ready' && children}
    </main>
  )
}

/** /admin/report-tab/view/:kind - one of the salary sheet viewers. */
export function ReportViewerTab() {
  const { kind = '' } = useParams()
  return <ReportTabShell name={REPORT_NAMES[kind]}><ReportViewer /></ReportTabShell>
}

/** /admin/report-tab/workflow/:stage - Salary Creator / Reviewer / Approver. */
export function WorkflowTab() {
  const { stage = '' } = useParams()
  const known = (['creation', 'review', 'approval'] as const).includes(stage as Stage)
  return <ReportTabShell name={REPORT_NAMES[stage]}>{known ? <SalaryWorkflow stage={stage as Stage} bare /> : <div className="alert-danger" role="alert">Unknown page.</div>}</ReportTabShell>
}
