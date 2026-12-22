import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Camera, ImagePlus, Trash2, UserRound } from 'lucide-react'
import { useId, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Field } from '@/components/ui/field'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { Spinner } from '@/components/ui/spinner'
import { preparePhoto } from '@/lib/chat'
import { maxCaption, photosKey, trustApi, type MyPhotos, type PhotoKind } from '@/lib/trust'

/**
 * The provider's profile photo and up to 8 photos of past work, as customers see them on the provider page.
 * Photos are shrunk in the browser first (1600 px, JPEG), like chat photos; the server removes their location data.
 */
export function PhotosCard() {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const photos = useQuery({ queryKey: photosKey, queryFn: trustApi.myPhotos })
  const [caption, setCaption] = useState('')
  const [problem, setProblem] = useState<string | null>(null)
  const save = (data: MyPhotos) => queryClient.setQueryData(photosKey, data)
  const add = useMutation({
    mutationFn: ({ kind, blob, text }: { kind: PhotoKind; blob: Blob; text?: string }) => trustApi.addPhoto(kind, blob, text),
    onSuccess: (data, vars) => {
      save(data)
      if (vars.kind === 'work') setCaption('')
    },
  })
  const remove = useMutation({ mutationFn: trustApi.deletePhoto, onSuccess: save })

  async function pick(kind: PhotoKind, file: File | undefined) {
    setProblem(null)
    if (!file) return
    const blob = await preparePhoto(file)
    if (!blob) {
      setProblem(t(file.type.startsWith('image/') ? 'photos.tooBig' : 'photos.notImage'))
      return
    }
    add.mutate({ kind, blob, text: kind === 'work' ? caption.trim() || undefined : undefined })
  }

  if (photos.isPending) return <Skeleton className="h-64" />
  if (photos.isError) return <Card><ErrorState message={photos.error.message} onRetry={() => void photos.refetch()} /></Card>
  const { profile, work, maxWork } = photos.data
  const full = work.length >= maxWork
  const busy = add.isPending || remove.isPending

  return (
    <Card className="p-5 sm:p-6">
      <h2 className="text-[17px] font-semibold text-ink">{t('photos.title')}</h2>
      <p className="mt-1 text-[15px] text-muted">{t('photos.description')}</p>

      <section aria-labelledby="profile-photo" className="mt-5 flex flex-wrap items-center gap-4">
        <span className="grid size-20 shrink-0 place-items-center overflow-hidden rounded-full bg-primary-tint text-primary-dark">
          {profile ? <img src={profile.url} alt={t('photos.profileAlt')} className="size-full object-cover" /> : <UserRound aria-hidden className="size-9" />}
        </span>
        <div className="flex min-w-0 flex-1 flex-col gap-2">
          <h3 id="profile-photo" className="text-[15px] font-semibold text-ink">{t('photos.profile')}</h3>
          <PickButton label={t(profile ? 'photos.changeProfile' : 'photos.addProfile')} icon={<Camera aria-hidden />} disabled={busy}
            onPick={(f) => void pick('profile', f)} variant="secondary" />
        </div>
      </section>

      <section aria-labelledby="work-photos" className="mt-6">
        <div className="flex items-baseline justify-between gap-3">
          <h3 id="work-photos" className="text-[15px] font-semibold text-ink">{t('photos.work')}</h3>
          <span className="text-[13px] tabular-nums text-muted">{t('photos.workCount', { count: work.length, max: maxWork })}</span>
        </div>
        {work.length === 0 ? (
          <p className="mt-2 text-[14px] text-muted">{t('photos.noWork')}</p>
        ) : (
          <ul className="mt-3 grid grid-cols-2 gap-3 sm:grid-cols-4">
            {work.map((p, i) => (
              <li key={p.id} className="relative overflow-hidden rounded-[var(--radius-control)] border border-border/70 bg-neutral-tint">
                <img src={p.url} alt={p.caption ?? t('photos.workAlt', { n: i + 1 })} className="aspect-square w-full object-cover" />
                {p.caption && <p className="truncate px-2 py-1.5 text-[12px] text-ink">{p.caption}</p>}
                <Button variant="ghost" size="icon" aria-label={t('photos.removeName', { n: i + 1 })} disabled={busy}
                  className="absolute right-1 top-1 bg-surface/90 text-danger hover:bg-danger-tint" onClick={() => remove.mutate(p.id)}>
                  <Trash2 aria-hidden />
                </Button>
              </li>
            ))}
          </ul>
        )}
        {full ? (
          <p className="mt-3 text-[14px] text-muted">{t('photos.full', { max: maxWork })}</p>
        ) : (
          <div className="mt-4 flex flex-wrap items-end gap-3">
            <Field className="min-w-0 flex-1 basis-64" label={t('photos.caption')} hint={t('photos.captionHint')} value={caption} maxLength={maxCaption}
              onChange={(e) => setCaption(e.target.value)} />
            <PickButton label={t('photos.addWork')} icon={<ImagePlus aria-hidden />} disabled={busy} onPick={(f) => void pick('work', f)} />
          </div>
        )}
      </section>

      <p className="mt-4 text-[13px] text-muted">{t('photos.rules')}</p>
      <div aria-live="polite" className="mt-2 min-h-5 text-[14px]">
        {add.isPending && <span className="inline-flex items-center gap-2 text-muted"><Spinner />{t('photos.uploading')}</span>}
        {(problem ?? add.error?.message ?? remove.error?.message) && <span role="alert" className="text-danger">{problem ?? add.error?.message ?? remove.error?.message}</span>}
      </div>
    </Card>
  )
}

/** A real file input behind a button, so it works with the keyboard and announces what it does. */
function PickButton({ label, icon, disabled, onPick, variant = 'primary' }: {
  label: string; icon: React.ReactNode; disabled: boolean; onPick: (file: File | undefined) => void; variant?: 'primary' | 'secondary'
}) {
  const id = useId()
  const input = useRef<HTMLInputElement>(null)
  return (
    <>
      <input ref={input} id={id} type="file" accept="image/jpeg,image/png" className="sr-only" aria-label={label} tabIndex={-1}
        onChange={(e) => { onPick(e.target.files?.[0]); e.target.value = '' }} />
      <Button type="button" variant={variant} disabled={disabled} className="w-fit" onClick={() => input.current?.click()}>{icon}{label}</Button>
    </>
  )
}
