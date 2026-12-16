import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Archive, ArchiveRestore, Pencil, Plus, Shapes } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { PageHeader } from '@/components/layout/PageHeader'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Dialog } from '@/components/ui/dialog'
import { EmptyState, ErrorState, Skeleton } from '@/components/ui/states'
import { Spinner } from '@/components/ui/spinner'
import { StatusPill } from '@/components/ui/status-pill'
import { adminApi, adminCategoriesKey, docTypeFallback, type AdminCategory } from '@/lib/admin'
import { cn } from '@/lib/utils'
import { CategoryDialog } from './CategoryDialog'

/**
 * /admin/categories: the kinds of jobs customers can book. Categories are data, so a new trade needs no app release.
 * Retiring hides a category from customers and new applications; existing providers keep it until it is restored.
 */
export function CategoriesPage() {
  const { t, i18n } = useTranslation()
  const queryClient = useQueryClient()
  const categories = useQuery({ queryKey: adminCategoriesKey, queryFn: adminApi.categories })
  const [editing, setEditing] = useState<AdminCategory | 'new' | null>(null)
  const [retiring, setRetiring] = useState<AdminCategory | null>(null)
  const toggle = useMutation({
    mutationFn: ({ id, active }: { id: string; active: boolean }) => adminApi.setCategoryActive(id, active),
    onSuccess: (updated) => {
      queryClient.setQueryData<AdminCategory[]>(adminCategoriesKey, (all) => all?.map((c) => (c.id === updated.id ? updated : c)))
      void queryClient.invalidateQueries({ queryKey: ['categories'] })
      setRetiring(null)
    },
  })
  const sorted = [...(categories.data ?? [])].sort((a, b) => Number(b.isActive) - Number(a.isActive) || a.sortOrder - b.sortOrder || a.nameEn.localeCompare(b.nameEn))
  const km = i18n.language === 'km'

  return (
    <div>
      <PageHeader title={t('categories.title')} description={t('categories.description')}
        actions={<Button onClick={() => setEditing('new')}><Plus aria-hidden />{t('categories.add')}</Button>} />
      {categories.isPending ? (
        <div className="flex flex-col gap-2">{[0, 1, 2, 3].map((i) => <Skeleton key={i} className="h-20" />)}</div>
      ) : categories.isError ? (
        <Card><ErrorState message={categories.error.message} onRetry={() => void categories.refetch()} /></Card>
      ) : sorted.length === 0 ? (
        <Card><EmptyState icon={Shapes} title={t('categories.empty')} body={t('categories.emptyBody')} /></Card>
      ) : (
        <Card>
          <ul className="divide-y divide-border/60">
            {sorted.map((c) => (
              <li key={c.id} className={cn('flex flex-wrap items-center gap-x-4 gap-y-3 px-4 py-4 sm:px-5', !c.isActive && 'bg-page/70')}>
                <div className="min-w-0 flex-1 basis-64">
                  <div className="flex flex-wrap items-center gap-2">
                    <h2 className={cn('text-[16px] font-semibold', c.isActive ? 'text-ink' : 'text-muted')}>{km && c.nameKm ? c.nameKm : c.nameEn}</h2>
                    {!c.isActive && <StatusPill kind="ended">{t('categories.retired')}</StatusPill>}
                  </div>
                  <p className="text-[14px] text-muted">{km ? c.nameEn : (c.nameKm ?? t('categories.noKhmer'))}</p>
                  <p className="mt-1.5 flex flex-wrap gap-x-3 gap-y-1 text-[13px] text-muted">
                    <span>{t(`categories.types.${c.defaultBookingType}`)}</span>
                    <span aria-hidden>·</span>
                    <span>{c.commissionOverride == null ? t('categories.standardFee') : t('categories.fee', { percent: c.commissionOverride })}</span>
                    <span aria-hidden>·</span>
                    <span>{t('categories.order', { n: c.sortOrder })}</span>
                  </p>
                  <ul aria-label={t('categories.documents')} className="mt-2 flex flex-wrap gap-1.5">
                    {c.requiredDocuments.map((d) => (
                      <li key={d} className="rounded-full bg-neutral-tint px-2.5 py-0.5 text-[12px] font-medium text-ink">{t(`apply.docs.${d}`, { defaultValue: docTypeFallback(d) })}</li>
                    ))}
                  </ul>
                </div>
                <div className="flex gap-2">
                  <Button variant="secondary" size="sm" className="min-h-11" onClick={() => setEditing(c)} aria-label={t('categories.editName', { name: c.nameEn })}>
                    <Pencil aria-hidden />{t('categories.edit')}
                  </Button>
                  {c.isActive ? (
                    <Button variant="ghost" size="sm" className="min-h-11" onClick={() => setRetiring(c)} aria-label={t('categories.retireName', { name: c.nameEn })}>
                      <Archive aria-hidden />{t('categories.retire')}
                    </Button>
                  ) : (
                    <Button variant="ghost" size="sm" className="min-h-11" disabled={toggle.isPending} onClick={() => toggle.mutate({ id: c.id, active: true })} aria-label={t('categories.restoreName', { name: c.nameEn })}>
                      <ArchiveRestore aria-hidden />{t('categories.restore')}
                    </Button>
                  )}
                </div>
              </li>
            ))}
          </ul>
        </Card>
      )}

      {editing && (
        <CategoryDialog category={editing === 'new' ? null : editing} nextOrder={Math.max(0, ...sorted.map((c) => c.sortOrder)) + 10}
          onClose={() => setEditing(null)} />
      )}

      <Dialog open={!!retiring} onOpenChange={(o) => !o && setRetiring(null)} title={t('categories.retireTitle', { name: retiring?.nameEn ?? '' })} description={t('categories.retireBody')}
        footer={<>
          <Button variant="ghost" onClick={() => setRetiring(null)}>{t('common.cancel')}</Button>
          <Button variant="danger" disabled={toggle.isPending} onClick={() => retiring && toggle.mutate({ id: retiring.id, active: false })}>
            {toggle.isPending ? <Spinner /> : <Archive aria-hidden />}{t('categories.retire')}
          </Button>
        </>}>
        {toggle.error && <p role="alert" className="text-[14px] text-danger">{toggle.error.message}</p>}
      </Dialog>
    </div>
  )
}
