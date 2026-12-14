import type { ReactNode } from 'react'
import { Link } from 'react-router-dom'
import LoginFlow from '@/pages/auth/LoginFlow'

// Each feature card shows a small sample of its own report (decorative, not real data), in the style of the old hero payslip.
const features: [string, string, string, () => ReactNode][] = [
  ['bi-receipt', 'Payslips', 'Every month’s payslip with the bank-transfer details, available as soon as payroll is approved.', PayslipSample],
  ['bi-calculator', 'Tax computation', 'Monthly and yearly tax computation sheets, laid out step by step.', TaxSample],
  ['bi-piggy-bank', 'Provident fund', 'Your PF certificate with opening balance, contributions, interest and closing balance.', PfSample],
  ['bi-award', 'Salary certificate', 'A salary certificate for the income year, ready when you need one.', CertificateSample],
  ['bi-envelope-paper', 'Investment letter', 'The taxable-investment notification letter for the income year.', LetterSample],
  ['bi-cash-coin', 'Cost to the company', 'What your employment costs the company, component by component.', CostSample],
]

/** The paper every sample sits on: tilted, shadowed, with a title and a "Sample" badge, like the old hero payslip. */
function SamplePaper({ icon, title, tilt, children }: { icon: string; title: string; tilt: string; children: ReactNode }) {
  return (
    <div className={`mb-5 flex min-h-[14.5rem] flex-col rounded-2xl border border-line-soft bg-surface p-4 shadow-lg transition group-hover:rotate-0 motion-reduce:transition-none ${tilt}`} aria-hidden>
      <div className="mb-3 flex items-center justify-between">
        <span className="text-sm font-semibold text-ink"><i className={`bi ${icon} mr-2 text-brand-ink`} />{title}</span>
        <span className="rounded-full bg-green-100 px-2 py-0.5 text-[10px] font-semibold text-green-700 dark:bg-green-950 dark:text-green-300">Sample</span>
      </div>
      <div className="flex flex-1 flex-col justify-center">{children}</div>
    </div>
  )
}
const bar = (w: string, c = 'bg-line') => <span className={`inline-block h-2 rounded-full ${c} ${w}`} />

function PayslipSample() {
  return (
    <SamplePaper icon="bi-file-earmark-text" title="Payslip" tilt="rotate-1">
      {[['Basic salary', 'w-20'], ['House rent', 'w-14'], ['Medical', 'w-10']].map(([l, w]) => (
        <div key={l} className="flex items-center justify-between border-b border-line-soft py-1.5 text-xs text-muted"><span>{l}</span>{bar(w)}</div>
      ))}
      <div className="flex items-center justify-between pt-2 text-xs font-semibold text-ink"><span>Net payable</span>{bar('w-24 h-2.5', 'bg-brand')}</div>
    </SamplePaper>
  )
}

function TaxSample() {
  return (
    <SamplePaper icon="bi-calculator" title="Tax computation" tilt="-rotate-1">
      <ol className="space-y-1.5 text-xs text-muted">
        {[['Total income', 'w-20', ''], ['Taxable income', 'w-16', 'pl-3'], ['Tax on slabs', 'w-12', 'pl-6'], ['Rebate', 'w-8', 'pl-9']].map(([l, w, pad], i) => (
          <li key={l} className={`flex items-center gap-2 ${pad}`}>
            <span className="grid h-4 w-4 shrink-0 place-items-center rounded-full bg-brand-soft text-[9px] font-bold text-brand-ink">{i + 1}</span>
            <span className="flex-1">{l}</span>{bar(w)}
          </li>
        ))}
      </ol>
      <div className="mt-2 flex items-center justify-between rounded-lg bg-brand-soft px-2 py-1 text-xs font-semibold text-brand-ink"><span>Tax payable</span>{bar('w-16', 'bg-brand')}</div>
    </SamplePaper>
  )
}

function PfSample() {
  const cols: [string, string, string][] = [['Opening', 'h-8', 'bg-line'], ['Own', 'h-11', 'bg-report/60'], ['Company', 'h-11', 'bg-report/60'], ['Interest', 'h-5', 'bg-amber-400'], ['Closing', 'h-16', 'bg-report']]
  return (
    <SamplePaper icon="bi-piggy-bank" title="PF statement" tilt="rotate-1">
      <div className="flex h-20 items-end justify-between gap-2 border-b border-line-soft px-1">
        {cols.map(([l, h, c]) => <span key={l} className={`w-full rounded-t-md ${h} ${c}`} />)}
      </div>
      <div className="mt-1 flex justify-between gap-2 px-1 text-[9px] text-muted">
        {cols.map(([l]) => <span key={l} className="w-full text-center">{l}</span>)}
      </div>
    </SamplePaper>
  )
}

function CertificateSample() {
  return (
    <SamplePaper icon="bi-award" title="Salary certificate" tilt="-rotate-1">
      <div className="rounded-lg border-4 border-double border-amber-300 p-3 text-center dark:border-amber-700">
        <p className="mb-2 font-serif text-xs font-bold tracking-widest text-ink">TO WHOM IT MAY CONCERN</p>
        <div className="mx-auto mb-1 w-5/6">{bar('w-full')}</div>
        <div className="mx-auto mb-3 w-2/3">{bar('w-full')}</div>
        <div className="flex items-end justify-between">
          <span className="grid h-9 w-9 place-items-center rounded-full bg-amber-400 text-amber-900"><i className="bi bi-patch-check-fill" /></span>
          <span className="w-20 border-t border-dashed border-muted pt-0.5 text-[9px] text-muted">Signature</span>
        </div>
      </div>
    </SamplePaper>
  )
}

function LetterSample() {
  return (
    <SamplePaper icon="bi-envelope-paper" title="Investment letter" tilt="rotate-1">
      <div className="relative rounded-lg bg-surface-2 p-3">
        <span className="absolute right-2 top-2 grid h-8 w-7 place-items-center rounded-sm border-2 border-dashed border-report text-report"><i className="bi bi-stars text-xs" /></span>
        <p className="mb-2 text-xs text-muted">Dear employee,</p>
        <div className="space-y-1.5">{bar('w-11/12')}{bar('w-full')}{bar('w-3/4')}</div>
        <div className="mt-2 flex items-center gap-2 text-xs font-semibold text-ink"><span>Investment limit</span>{bar('w-14', 'bg-report')}</div>
      </div>
    </SamplePaper>
  )
}

function CostSample() {
  const parts: [string, string, string][] = [['Salary', 'w-[55%]', 'bg-brand'], ['Bonus', 'w-[15%]', 'bg-report'], ['PF', 'w-[18%]', 'bg-amber-400'], ['Other', 'w-[12%]', 'bg-rose-400']]
  return (
    <SamplePaper icon="bi-cash-coin" title="Cost to the company" tilt="-rotate-1">
      <div className="mb-3 flex h-4 overflow-hidden rounded-full">{parts.map(([l, w, c]) => <span key={l} className={`${w} ${c}`} />)}</div>
      <ul className="grid grid-cols-2 gap-x-3 gap-y-1 text-xs text-muted">
        {parts.map(([l, , c]) => <li key={l} className="flex items-center gap-1.5"><span className={`h-2.5 w-2.5 rounded-full ${c}`} />{l}</li>)}
      </ul>
      <div className="mt-2 flex items-center justify-between border-t border-line-soft pt-2 text-xs font-semibold text-ink"><span>Total cost</span>{bar('w-20 h-2.5', 'bg-brand')}</div>
    </SamplePaper>
  )
}

const steps = [
  ['1', 'Create your account', 'Register with your employee ID and company, then confirm it from the link we e-mail you.'],
  ['2', 'Sign in securely', 'Sign in with your user name and password; a one-time code protects your account.'],
  ['3', 'Open what you need', 'Choose the income year and month, and open the report — payslip, tax, PF or certificate.'],
]
const trust = [
  ['bi-shield-lock', 'One-time code', 'A verification code protects every sign-in.'],
  ['bi-key', 'Strong passwords', 'Upper and lower case, a number and a symbol are required.'],
  ['bi-lock', 'Account lock', 'Repeated wrong passwords lock the account until HR unlocks it.'],
  ['bi-moon-stars', 'Day & night mode', 'Easy on the eyes at any hour.'],
]

function Section({ title, lead, tint, children }: { title?: string; lead?: string; tint?: boolean; children: ReactNode }) {
  return (
    <section className={`py-16 ${tint ? 'bg-surface-2' : ''}`}>
      <div className="mx-auto max-w-6xl px-4">
        {title && (
          <div className="mx-auto mb-10 max-w-2xl text-center">
            <h2 className="text-3xl font-bold tracking-tight text-ink">{title}</h2>
            {lead && <p className="mt-2 text-muted">{lead}</p>}
          </div>
        )}
        {children}
      </div>
    </section>
  )
}

export default function Landing() {
  return (
    <>
      {/* 1. Hero */}
      <section className="bg-[radial-gradient(60rem_28rem_at_85%_-10%,rgba(79,70,229,.18),transparent_60%),radial-gradient(40rem_24rem_at_-5%_30%,rgba(23,162,184,.12),transparent_60%)] py-20">
        <div className="mx-auto grid max-w-6xl items-center gap-12 px-4 lg:grid-cols-2">
          <div className="fade-up">
            <span className="mb-4 inline-flex items-center gap-1 rounded-full bg-brand-soft px-3 py-1 text-sm font-semibold text-brand-ink">
              <i className="bi bi-shield-check" aria-hidden /> Secure employee &amp; payroll portal
            </span>
            <h1 className="mb-4 text-4xl font-extrabold leading-tight tracking-tight text-ink sm:text-5xl">
              Your payroll, <span className="text-brand-ink">all in one place.</span>
            </h1>
            <p className="max-w-xl text-lg text-muted">
              BCSHRS gives every employee a private, always-available view of their payslips, tax papers and provident fund — and gives HR and payroll teams the tools to run it.
            </p>
            <div className="mt-8 flex flex-wrap gap-3">
              <Link to="/login" className="btn-brand h-auto px-8 py-3 text-base"><i className="bi bi-box-arrow-in-right" aria-hidden /> Sign in</Link>
              <Link to="/register" className="btn-report h-auto px-8 py-3 text-base">Create an account</Link>
            </div>
          </div>

          {/* Member sign in, in place of the old payslip illustration */}
          <div className="fade-up mx-auto w-full max-w-md">
            <LoginFlow area="member" embedded />
          </div>
        </div>
      </section>

      {/* 2. What you get */}
      <Section title="Everything you need, when you need it" lead="No more waiting for a printout or a reply to an e-mail — open it, read it, download it.">
        <div className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
          {features.map(([icon, title, text, Sample]) => (
            <div key={title} className="group card bg-[radial-gradient(18rem_10rem_at_80%_0%,rgba(79,70,229,.10),transparent_70%)] p-6 transition hover:-translate-y-1 hover:shadow-md">
              <Sample />
              <h3 className="mb-1 flex items-center gap-2 text-lg font-semibold text-ink"><i className={`bi ${icon} text-brand-ink`} aria-hidden />{title}</h3>
              <p className="text-sm text-muted">{text}</p>
            </div>
          ))}
        </div>
      </Section>

      {/* 3. How it works */}
      <Section title="Up and running in three steps" tint>
        <div className="grid gap-5 md:grid-cols-3">
          {steps.map(([n, title, text]) => (
            <div key={n} className="card p-6">
              <span className="mb-3 grid h-10 w-10 place-items-center rounded-full bg-brand font-bold text-white">{n}</span>
              <h3 className="mb-1 text-lg font-semibold text-ink">{title}</h3>
              <p className="text-sm text-muted">{text}</p>
            </div>
          ))}
        </div>
      </Section>

      {/* 4. Trust */}
      <Section tint>
        <div className="grid grid-cols-2 gap-6 text-center lg:grid-cols-4">
          {trust.map(([icon, title, text]) => (
            <div key={title}>
              <i className={`bi ${icon} text-3xl text-brand-ink`} aria-hidden />
              <h3 className="mt-2 font-semibold text-ink">{title}</h3>
              <p className="text-sm text-muted">{text}</p>
            </div>
          ))}
        </div>
      </Section>

      {/* 5. Closing call to action */}
      <section className="cta-gradient py-14 text-center">
        <div className="mx-auto max-w-2xl px-4">
          <h2 className="mb-2 text-2xl font-bold">Ready to see your payslip?</h2>
          <p className="mb-6 opacity-90">Sign in, or create an account with your employee ID.</p>
          <div className="flex flex-wrap justify-center gap-3">
            <Link to="/login" className="btn bg-white px-8 text-[#4338ca] hover:bg-[#eef0fd]">Sign in</Link>
            <Link to="/register" className="btn border border-white/70 px-8 text-white hover:bg-white/10">Create an account</Link>
          </div>
        </div>
      </section>
    </>
  )
}
