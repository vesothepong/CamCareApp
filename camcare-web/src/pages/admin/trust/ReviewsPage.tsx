import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Eye, EyeOff, Star } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { PageHeader } from '@/components/layout/PageHeader'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Dialog } from '@/components/ui/dialog'
import { Field } from '@/components/ui/field'
import { EmptyState, ErrorState, Skeleton } from '@/components/ui/states'
import { Spinner } from '@/components/ui/spinner'
import { ReviewReasons } from '@/components/trust/ReviewReasons'
import { Stars } from '@/components/trust/Stars'
import { StatusPill } from '@/components/ui/status-pill'
import { day, type Language } from '@/lib/format'
import { trustApi, type AdminReview, type ReviewFilter } from '@/lib/trust'
import { cn } from '@/lib/utils'
import { Pager, SearchBox, useListFilter } from '../console/ListParts'

const tabs: ReviewFilter[] = ['all', 'reported', 'hidden']

/** /admin/reviews: every review. Hide one that breaks the rules, with a reason that is kept; show it again if needed. */
export function AdminReviewsPage() {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const [filter, update] = useListFilter()
  const tab = (filter.status || 'all') as ReviewFilter
  const key = ['admin', 'reviews', filter]
  const queryClient = useQueryClient()
  const list = useQuery({ queryKey: key, queryFn: () => trustApi.adminReviews({ ...filter, status: tab === 'all' ? '' : tab }), placeholderData: keepPreviousData })
  const [hiding, setHiding] = useState<AdminReview | null>(null)
  const show = useMutation({ mutationFn: trustApi.showReview, onSuccess: () => void queryClient.invalidateQueries({ queryKey: ['admin', 'reviews'] }) })

  return (
    <div>
      <PageHeader title={t('nav.reviews')} description={t('adminTrust.reviewsDescription')} />
      <div role="tablist" aria-label={t('adminTrust.reviewTabsLabel')} className="mb-3 flex gap-1 rounded-full bg-neutral-tint p-1 sm:w-fit">
        {tabs.map((x) => (
          <button key={x} role="tab" type="button" aria-selected={tab === x} onClick={() => update({ status: x === 'all' ? '' : x })}
            className={cn('min-h-10 rounded-full px-4 text-[14px] font-medium transition-colors', tab === x ? 'bg-surface text-primary-dark shadow-sm' : 'text-muted hover:text-ink')}>
            {t(`adminTrust.reviewTabs.${x}`)}
          </button>
        ))}
      </div>
      <div className="mb-4 flex"><SearchBox value={filter.q ?? ''} label={t('adminTrust.searchReviews')} onSearch={(q) => update({ q })} /></div>

      {list.isPending ? (
        <div className="flex flex-col gap-3">{[0, 1, 2].map((i) => <Skeleton key={i} className="h-28" />)}</div>
      ) : list.isError ? (
        <Card><ErrorState message={list.error.message} onRetry={() => void list.refetch()} /></Card>
      ) : list.data.items.length === 0 ? (
        <Card><EmptyState icon={Star} title={t('adminTrust.noReviews')} body={t('console.noResultsBody')} /></Card>
      ) : (
        <Card className={cn('overflow-hidden transition-opacity', list.isPlaceholderData && 'opacity-60')}>
          <ul className="divide-y divide-border/60">
            {list.data.items.map((r) => (
              <li key={r.id} className={cn('px-4 py-4 sm:px-5', r.hidden && 'bg-neutral-tint/60')}>
                <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
                  <Stars rating={r.rating} />
                  <span className="text-[15px] font-semibold text-ink">{r.providerName}</span>
                  <span className="text-[13px] text-muted">{t('adminTrust.by', { name: r.authorName })} · {r.bookingCode} · {day(r.createdAt, language)}</span>
                  {r.openReports > 0 && <StatusPill kind="waiting">{t('adminTrust.openReports', { count: r.openReports })}</StatusPill>}
                  {r.hidden && <StatusPill kind="ended">{t('adminTrust.hidden')}</StatusPill>}
                </div>
                <ReviewReasons reasons={r.reasons} />
                {r.comment ? <p className={cn('mt-1.5 whitespace-pre-line text-[15px]', r.hidden ? 'text-muted' : 'text-ink')}>{r.comment}</p>
                  : !r.reasons?.length && <p className="mt-1.5 text-[14px] italic text-muted">{t('providerReviews.noComment')}</p>}
                {r.hidden && r.hiddenReason && <p className="mt-1 text-[14px] text-muted">{t('adminTrust.hiddenBecause', { reason: r.hiddenReason })}</p>}
                <div className="mt-2">
                  {r.hidden ? (
                    <Button variant="secondary" size="sm" className="min-h-11" disabled={show.isPending} onClick={() => show.mutate(r.id)}>
                      <Eye aria-hidden />{t('adminTrust.show')}
                    </Button>
                  ) : (
                    <Button variant="ghost" size="sm" className="min-h-11 text-danger hover:bg-danger-tint"
                      aria-label={t('adminTrust.hideName', { name: r.authorName })} onClick={() => setHiding(r)}>
                      <EyeOff aria-hidden />{t('adminTrust.hide')}
                    </Button>
                  )}
                </div>
              </li>
            ))}
          </ul>
          <Pager page={list.data.page} pageSize={list.data.pageSize} total={list.data.total} onPage={(page) => update({ page })} />
        </Card>
      )}
      {show.error && <p role="alert" className="mt-3 text-[14px] text-danger">{show.error.message}</p>}
      {hiding && <HideDialog review={hiding} onClose={() => setHiding(null)} />}
    </div>
  )
}

function HideDialog({ review, onClose }: { review: AdminReview; onClose: () => void }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const [reason, setReason] = useState('')
  const [tried, setTried] = useState(false)
  const ok = reason.trim().length >= 3
  const hide = useMutation({
    mutationFn: () => trustApi.hideReview(review.id, reason.trim()),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['admin'] })
      onClose()
    },
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()} title={t('adminTrust.hideTitle')}
      description={t('adminTrust.hideBody', { provider: review.providerName, author: review.authorName })}
      footer={<>
        <Button variant="ghost" onClick={onClose}>{t('common.cancel')}</Button>
        <Button variant="danger" disabled={hide.isPending} onClick={() => { setTried(true); if (ok) hide.mutate() }}>{hide.isPending && <Spinner />}{t('adminTrust.hide')}</Button>
      </>}>
      <Field label={t('adminTrust.hideReason')} hint={t('adminTrust.hideReasonHint')} value={reason} maxLength={300}
        onChange={(e) => setReason(e.target.value)} error={tried && !ok ? t('adminTrust.hideReasonNeeded') : null} />
      {hide.error && <p role="alert" className="mt-3 text-[14px] text-danger">{hide.error.message}</p>}
    </Dialog>
  )
}
