import { useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { adminApi } from '@/lib/api'
import { MenuId, useMenuPermission } from '@/lib/menus'
import { FlashBar, PageHeader, useFlash } from '@/components/admin'
import { Field, BusyLabel } from '@/components/ui'

const types = ['Header', 'Footer', 'Signature', 'Logo']
const baseURL = import.meta.env.VITE_API_URL ?? 'http://localhost:5223'

/** LEGACY: AdminPages/UploadHeader.aspx (menu 24) — your company's Header / Footer / Signature / Logo image (jpg, png, gif; max 1 MB; a logo at most 100x100). */
export default function UploadHeader() {
  const perm = useMenuPermission(MenuId.UploadHeader)
  const { flash, ok, fail, error } = useFlash()
  const [imageType, setImageType] = useState('Header')
  const [file, setFile] = useState<File | null>(null)
  const [preview, setPreview] = useState<string | null>(null)
  const [savedType, setSavedType] = useState('')          // the image type of the preview (its alt text, WCAG 1.1.1)

  const upload = useMutation({
    mutationFn: async () => {
      const body = new FormData()
      body.append('imageType', imageType)
      if (file) body.append('file', file)
      return (await adminApi.post<{ message: string; preview: string }>('/api/admin/upload-header', body)).data
    },
    onSuccess: (d) => { ok(d.message); setPreview(`${baseURL}/${d.preview}?t=${Date.now()}`); setSavedType(imageType); setFile(null) }, onError: fail,
  })

  return (
    <div>
      <PageHeader title="Upload Header" subtitle="Others" />
      <FlashBar flash={flash} />
      <form onSubmit={(e) => { e.preventDefault(); if (!file) return error('Please select a file.'); upload.mutate() }} className="card max-w-xl p-5">
        <Field label="Image type" htmlFor="it">
          <select id="it" className="form-control" value={imageType} onChange={(e) => setImageType(e.target.value)}>{types.map((t) => <option key={t}>{t}</option>)}</select>
        </Field>
        <Field label="Image file" htmlFor="if">
          <input key={String(upload.isSuccess)} id="if" type="file" accept=".jpg,.jpeg,.png,.gif" className="form-control" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
        </Field>
        {perm.create && <button aria-busy={upload.isPending || undefined} className="btn-brand" disabled={upload.isPending || !file}><BusyLabel busy={upload.isPending}>{'Upload'}</BusyLabel></button>}
      </form>
      {preview && <div className="card mt-5 max-w-xl p-5"><p className="mb-2 text-sm text-muted">Saved image</p><img src={preview} alt={`Saved ${savedType} image`} className="max-h-48 border border-line" /></div>}
    </div>
  )
}
