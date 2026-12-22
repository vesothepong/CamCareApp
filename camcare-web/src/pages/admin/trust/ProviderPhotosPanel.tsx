import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Trash2 } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/states'
import { trustApi, type MyPhotos } from '@/lib/trust'

/**
 * A provider's photos as the admin sees them, with Remove for one that breaks the rules: contact details or prices,
 * someone else's face, or not real work. Removals are written to the audit log.
 */
export function ProviderPhotosPanel({ providerId }: { providerId: string }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const key = ['admin', 'photos', providerId]
  const photos = useQuery({ queryKey: key, queryFn: () => trustApi.providerPhotos(providerId) })
  const remove = useMutation({
    mutationFn: (photoId: string) => trustApi.removeProviderPhoto(providerId, photoId),
    onSuccess: (data) => queryClient.setQueryData<MyPhotos>(key, data),
  })

  if (photos.isPending) return <Skeleton className="h-32" />
  if (photos.isError) return <p role="alert" className="text-[14px] text-danger">{photos.error.message}</p>
  const all = [...(photos.data.profile ? [photos.data.profile] : []), ...photos.data.work]

  return (
    <section aria-labelledby="photos-title">
      <h2 id="photos-title" className="mb-1 text-[17px] font-semibold text-ink">{t('adminTrust.photos')}</h2>
      <p className="mb-3 text-[14px] text-muted">{t('adminTrust.photosDescription')}</p>
      {all.length === 0 ? <p className="text-[14px] text-muted">{t('adminTrust.noPhotos')}</p> : (
        <ul className="grid grid-cols-3 gap-3 sm:grid-cols-4">
          {all.map((p, i) => (
            <li key={p.id} className="relative overflow-hidden rounded-[var(--radius-control)] border border-border/70 bg-neutral-tint">
              <img src={p.url} alt={p.kind === 'profile' ? t('photos.profileAlt') : (p.caption ?? t('photos.workAlt', { n: photos.data.profile ? i : i + 1 }))} className="aspect-square w-full object-cover" />
              {p.kind === 'profile' && <span className="absolute left-1 top-1 rounded-full bg-surface/90 px-2 py-0.5 text-[11px] font-medium text-ink">{t('photos.profile')}</span>}
              <Button variant="ghost" size="icon" aria-label={t('adminTrust.removePhoto', { n: i + 1 })} disabled={remove.isPending}
                className="absolute right-1 top-1 bg-surface/90 text-danger hover:bg-danger-tint" onClick={() => remove.mutate(p.id)}>
                <Trash2 aria-hidden />
              </Button>
            </li>
          ))}
        </ul>
      )}
      {remove.error && <p role="alert" className="mt-2 text-[14px] text-danger">{remove.error.message}</p>}
    </section>
  )
}
