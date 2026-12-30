import { Camera, X } from 'lucide-react'
import { useRef } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { preparePhoto } from '@/lib/chat'

export type PickedPhoto = { blob: Blob; preview: string }

/** One photo for a report: a button until there is one, then the photo with a way to take it out. */
export function PhotoInput({ photo, onPhoto, bad, onBad }: {
  photo: PickedPhoto | null
  onPhoto: (photo: PickedPhoto | null) => void
  bad: boolean
  onBad: (bad: boolean) => void
}) {
  const { t } = useTranslation()
  const input = useRef<HTMLInputElement>(null)

  function replace(next: PickedPhoto | null) {
    if (photo) URL.revokeObjectURL(photo.preview)
    onPhoto(next)
  }

  async function pick(file: File) {
    const blob = await preparePhoto(file)
    onBad(!blob)
    if (blob) replace({ blob, preview: URL.createObjectURL(blob) })
  }

  return (
    <>
      <input ref={input} type="file" accept="image/*" className="hidden" aria-label={t('problem.addPhoto')}
        onChange={(e) => { const f = e.target.files?.[0]; if (f) void pick(f); e.target.value = '' }} />
      {photo ? (
        <div className="flex items-center gap-3">
          <img src={photo.preview} alt={t('problem.yourPhoto')} className="size-24 rounded-[var(--radius-field)] bg-neutral-tint object-cover" />
          <Button type="button" variant="ghost" size="sm" className="min-h-11" onClick={() => replace(null)}><X aria-hidden />{t('problem.removePhoto')}</Button>
        </div>
      ) : (
        <Button type="button" variant="secondary" onClick={() => input.current?.click()}><Camera aria-hidden />{t('problem.addPhoto')}</Button>
      )}
      {bad && <p role="alert" className="mt-1 text-[13px] font-medium text-danger">{t('chat.photoBad')}</p>}
    </>
  )
}
