import { useEffect, useRef, useState } from 'react'
import type { AxiosInstance } from 'axios'
import { SkeletonCard } from '@/components/ui'
import { Modal, PdfFrame, apiMessage, printPdf } from '@/components/report'

interface PdfItem { id: number; description: string; createdDate: string; fileName: string }
type Open = { item: PdfItem; blob: Blob; url: string }

/**
 * LEGACY: the "Others  Reports" window (employee.js / employeer.js, PDFReport1 / PDFReport2): a table SL / Description / Created Date / File Link of the PDF files HR published for an employee; a link opened
 * the file in a new tab. Here the file is behind the login (the API checks who asks), so a link loads it and shows it in this window, with Back, Save and Print. The empty answer is the legacy text.
 */
export function PdfListWindow({ api, listUrl, params, fileUrl, title, onClose }: {
  api: AxiosInstance; listUrl: string; params?: Record<string, unknown>; fileUrl: (id: number) => string; title: string; onClose: () => void
}) {
  const [items, setItems] = useState<PdfItem[] | null>(null)
  const [message, setMessage] = useState('')
  const [file, setFile] = useState<Open | null>(null)
  const [busy, setBusy] = useState<number | null>(null)
  const frame = useRef<HTMLIFrameElement>(null)
  const paramsKey = JSON.stringify(params ?? {})

  useEffect(() => {
    let cancelled = false
    setItems(null); setMessage('')
    api.get<PdfItem[]>(listUrl, { params })
      .then((r) => { if (!cancelled) setItems(r.data) })
      .catch(async (e) => { if (!cancelled) setMessage(await apiMessage(e)) })
    return () => { cancelled = true }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [api, listUrl, paramsKey])

  // the address of the open file is released when another file replaces it or the window closes
  const url = file?.url ?? null
  useEffect(() => () => { if (url) URL.revokeObjectURL(url) }, [url])

  async function show(item: PdfItem) {
    setBusy(item.id); setMessage('')
    try {
      const res = await api.get<Blob>(fileUrl(item.id), { responseType: 'blob' })
      setFile({ item, blob: res.data, url: URL.createObjectURL(res.data) })
    } catch (e) { setMessage(await apiMessage(e)) } finally { setBusy(null) }
  }

  function save() {
    if (!file) return
    const a = document.createElement('a')
    a.href = file.url
    a.download = file.item.fileName.toLowerCase().endsWith('.pdf') ? file.item.fileName : `${file.item.fileName}.pdf`
    a.click()
  }

  return (
    <Modal title={title} wide onClose={onClose}>
      <div className="flex flex-wrap gap-2 border-b border-line p-3">
        <button type="button" className="btn-report" onClick={onClose}>Close</button>
        {file && <button type="button" className="btn-report" onClick={() => setFile(null)}>Back to the list</button>}
        {file && <button type="button" className="btn-report" onClick={save}>Save as PDF</button>}
        {file && <button type="button" className="btn-report" onClick={() => printPdf(file.blob)}>Print</button>}
      </div>
      <div className="min-h-0 flex-1 overflow-auto p-3" role="region" aria-label="Others reports" tabIndex={0}>
        {/* the message is always a failure (list or file could not be loaded): an alert, not a status (WCAG 4.1.3) */}
        {message && <div className="alert-info mb-3" role="alert">{message}</div>}
        {!file && items === null && !message && <SkeletonCard lines={5} label="Loading the list…" />}
        {!file && items && (
          <table className="w-full text-sm">
            <caption className="sr-only">Published PDF reports</caption>
            <thead>
              <tr className="border-b border-line text-left text-ink">
                <th scope="col" className="py-2 pr-3">SL</th>
                <th scope="col" className="py-2 pr-3">Description</th>
                <th scope="col" className="py-2 pr-3">Created Date</th>
                <th scope="col" className="py-2">File Link</th>
              </tr>
            </thead>
            <tbody>
              {items.map((p, i) => (
                <tr key={p.id} className="border-b border-line even:bg-black/[0.03]">
                  <td className="py-2 pr-3">{i + 1}</td>
                  <td className="py-2 pr-3">{p.description}</td>
                  <td className="py-2 pr-3">{p.createdDate}</td>
                  <td className="py-2">
                    <button type="button" className="text-left underline" disabled={busy === p.id} onClick={() => show(p)}>
                      {p.fileName}<span className="sr-only"> ({p.description}), opens the PDF in this window</span>
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {file && <PdfFrame frameRef={frame} url={file.url} title={`${file.item.description} (PDF)`} />}
      </div>
      {/* the end of the window: Tab leaves the PDF frame onto this button, so the focus never falls out of the window */}
      <div className="flex justify-end border-t border-line p-3"><button type="button" className="btn-report" onClick={onClose}>Close</button></div>
    </Modal>
  )
}
