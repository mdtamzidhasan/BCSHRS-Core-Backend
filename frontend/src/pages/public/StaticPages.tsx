import { Link } from 'react-router-dom'
import aboutHtml from '@/content/about.html?raw'
import termsHtml from '@/content/terms.html?raw'
import privacyHtml from '@/content/privacy.html?raw'
import reasonHtml from '@/content/reason-of-share.html?raw'

// The HTML is our own legacy text shipped in the bundle (src/content), never user input.
function Legal({ title, html }: { title: string; html: string }) {
  return (
    <div className="card mx-auto max-w-4xl p-6 md:p-10">
      <h1 className="sr-only">{title}</h1>
      <div className="legal" dangerouslySetInnerHTML={{ __html: html }} />
    </div>
  )
}

export const About = () => <Legal title="About" html={aboutHtml} />
export const Terms = () => <Legal title="Terms of Use" html={termsHtml} />
export const Privacy = () => <Legal title="Privacy Statement" html={privacyHtml} />
// LEGACY: ReasonofShare.aspx — "Why i will share this information?" of the sign-up page (the consent to processing of personal information).
export const ReasonOfShare = () => <Legal title="Why i will share this information?" html={reasonHtml} />

const offices = [
  { title: 'Registered Office:', address: ['JHK Windcel,', 'Level- 4, Western Block', 'KA- 90,Pragoti Saroni,', 'Dhaka- 1229'], phone: 'Phone: +88 02 841 3114' },
  { title: 'Corporate Office:', address: ['Vertex Prominent', 'GA- 16/1, 1st Floor', 'Mohakhali, Dhaka- 1212'], phone: '+88 09611 002202' },
]

// LEGACY: Contact.aspx — the two offices, the same details.
export function Contact() {
  return (
    <div className="mx-auto grid max-w-4xl gap-5 md:grid-cols-2">
      <h1 className="sr-only">Contact</h1>
      {offices.map((o) => (
        <div key={o.title} className="card overflow-hidden">
          <div className="border-b border-line-soft bg-surface-2 px-4 py-3 font-semibold text-ink"><i className="bi bi-building mr-2" aria-hidden />{o.title}</div>
          <ul className="space-y-3 p-4 text-sm text-ink">
            <li className="flex gap-2"><i className="bi bi-person-vcard" aria-hidden /><span>{o.address.map((l, i) => <span key={i}>{l}<br /></span>)}</span></li>
            <li className="flex gap-2"><i className="bi bi-envelope" aria-hidden /><a className="text-brand-ink underline hover:no-underline" href="mailto:infobd@deloitte.com">infobd@deloitte.com</a></li>
            <li className="flex gap-2"><i className="bi bi-telephone" aria-hidden />{o.phone}</li>
            <li className="flex gap-2"><i className="bi bi-geo-alt" aria-hidden /><a className="text-brand-ink underline hover:no-underline" target="_blank" rel="noreferrer" href="https://www2.deloitte.com/bd/en/footerlinks/office-locator.html?icid=bottom_office-locator">Our offices<span className="sr-only"> (opens in a new tab)</span></a></li>
          </ul>
        </div>
      ))}
    </div>
  )
}

// Accessibility statement (WCAG 2.2 / 2.4.x): what is done, what is known to be missing, how to ask for help. Keep it true: update it with every audit.
export function Accessibility() {
  return (
    <div className="card mx-auto max-w-4xl p-6 md:p-10">
      <div className="legal">
        <h1 className="mb-4 text-2xl font-bold">Accessibility statement</h1>
        <p>
          BCSHRS aims to be usable by everyone, including people who use a screen reader, a keyboard only, voice control, magnification or a high-contrast setting.
          The target is the Web Content Accessibility Guidelines (WCAG) 2.2, level AA, for the website and the mobile app.
        </p>

        <h2>Status</h2>
        <p>BCSHRS <b>partly conforms</b> with WCAG 2.2 AA: some parts do not meet the standard yet (see “Known limitations”). Last reviewed: 30 November 2026 (automatic scan with axe-core of the public pages, the sign-in pages and part of the member and admin pages, in light and dark theme; code review of the website, the mobile app and the server).</p>

        <h2>What is in place</h2>
        <ul>
          <li>A “Skip to main content” link, one main heading per page, landmarks and a page title that changes with every page.</li>
          <li>Form fields have labels. On the sign-in, registration, help and member pages an error is written next to its field and read out by a screen reader; on most admin pages the error is a message at the top of the page.</li>
          <li>Keyboard use of the whole website, a visible focus mark, and dialogs that keep the focus inside until they are closed.</li>
          <li>Text and controls are checked for the 4.5:1 / 3:1 colour-contrast ratios, also in dark theme. The public pages are tested at 320 px width (400 % zoom); the member and admin pages are not tested at that width yet.</li>
          <li>Messages stay on the screen until they are closed; the mobile app announces its messages to the screen reader and respects the “reduce motion” and font-size settings.</li>
        </ul>

        <h2>Known limitations</h2>
        <ul>
          <li>Wide report tables scroll sideways; they can be reached and scrolled with the keyboard, but a very large report is long to read with a screen reader.</li>
          <li>The report preview inside the mobile app is a picture of the PDF pages and a screen reader cannot read it. Use “Save as PDF” to open the file in your PDF reader, or the card view of the report.</li>
          <li>PDF payslips and certificates are not yet tagged PDF (PDF/UA).</li>
          <li>The registration and help forms use a small arithmetic question as a security check; there is no other way to pass it yet. If it stops you, contact us (see below).</li>
          <li>Some admin actions take effect at once, without a question to confirm them (for example creating the next PF year, approving the change report and sending an instant message).</li>
          <li>The pages have only been tested with automatic tools and by reading the code; testing with NVDA, VoiceOver and TalkBack and in Windows high-contrast mode is still to be done.</li>
        </ul>

        <h2>Tell us about a problem</h2>
        <p>
          If something on BCSHRS is hard or impossible for you to use, please write to us through the details on the <Link to="/contact" className="text-brand-ink underline hover:no-underline">Contact page</Link>,
          say which page or screen it is and what you use (browser or phone, and assistive technology). We will answer and, where we can, give you the information another way.
        </p>
      </div>
    </div>
  )
}
