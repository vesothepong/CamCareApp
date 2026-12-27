import { useQuery } from '@tanstack/react-query'
import { Flag, Star } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { PageHeader } from '@/components/layout/PageHeader'
import { ReportDialog } from '@/components/trust/ReportDialog'
import { ReviewReasons } from '@/components/trust/ReviewReasons'
import { Stars } from '@/components/trust/Stars'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { EmptyState, ErrorState, Skeleton } from '@/components/ui/states'
import { StatusPill } from '@/components/ui/status-pill'
import { ApiError } from '@/lib/api'
import { day, type Language } from '@/lib/format'
import { useSession } from '@/lib/session'
import { myReportsKey, reviewReasons, trustApi, type PublicReview } from '@/lib/trust'

/**
 * /provider/reviews: what customers wrote, newest first, as the public provider page shows it. A review that breaks the
 * rules (insults, personal details, not a real job) can be reported; one the provider simply dislikes stays up.
 */
export function ProviderReviewsPage() {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const state = useSession()
  const providerId = state.status === 'signedIn' ? state.me.id : ''
  const [page, setPage] = useState(1)
  const reviews = useQuery({ queryKey: ['provider', 'reviews', providerId, page], queryFn: () => trustApi.myReviews(providerId, page), enabled: !!providerId })
  const mine = useQuery({ queryKey: myReportsKey, queryFn: trustApi.myReports })
  const [reporting, setReporting] = useState<PublicReview | null>(null)
  const notVerified = reviews.error instanceof ApiError && reviews.error.status === 404

  return (
    <div className="max-w-3xl">
      <PageHeader title={t('nav.reviews')} description={t('providerReviews.description')} />
      {reviews.isPending ? (
        <div className="flex flex-col gap-3">{[0, 1, 2].map((i) => <Skeleton key={i} className="h-28" />)}</div>
      ) : notVerified ? (
        <Card><EmptyState icon={Star} title={t('providerReviews.none')} body={t('providerReviews.notVerified')} /></Card>
      ) : reviews.isError ? (
        <Card><ErrorState message={reviews.error.message} onRetry={() => void reviews.refetch()} /></Card>
      ) : reviews.data.items.length === 0 ? (
        <Card><EmptyState icon={Star} title={t('providerReviews.none')} body={t('providerReviews.noneBody')} /></Card>
      ) : (
        <>
          <p className="mb-3 text-[14px] text-muted">{t('providerReviews.count', { count: reviews.data.total })}</p>
          <ul className="flex flex-col gap-3">
            {reviews.data.items.map((r) => {
              const reported = mine.data?.some((m) => m.reviewId === r.id && m.status === 'open')
              return (
                <li key={r.id}>
                  <Card className="p-4 sm:p-5">
                    <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
                      <Stars rating={r.rating} />
                      <span className="text-[15px] font-semibold text-ink">{r.authorName}</span>
                      <span className="text-[13px] text-muted">{r.serviceTitle} · {day(r.createdAt, language)}</span>
                    </div>
                    <ReviewReasons reasons={r.reasons} />
                    {r.comment ? <p className="mt-2 whitespace-pre-line text-[15px] text-ink">{r.comment}</p>
                      : !r.reasons?.length && <p className="mt-2 text-[14px] italic text-muted">{t('providerReviews.noComment')}</p>}
                    <div className="mt-3">
                      {reported ? <StatusPill kind="waiting">{t('providerReviews.reported')}</StatusPill> : (
                        <Button variant="ghost" size="sm" className="min-h-11 text-danger hover:bg-danger-tint"
                          aria-label={t('providerReviews.reportName', { name: r.authorName })} onClick={() => setReporting(r)}>
                          <Flag aria-hidden />{t('trust.reportReview')}
                        </Button>
                      )}
                    </div>
                  </Card>
                </li>
              )
            })}
          </ul>
          {reviews.data.total > reviews.data.pageSize && (
            <div className="mt-4 flex justify-between gap-3">
              <Button variant="secondary" disabled={page <= 1} onClick={() => setPage(page - 1)}>{t('console.previous')}</Button>
              <Button variant="secondary" disabled={page * reviews.data.pageSize >= reviews.data.total} onClick={() => setPage(page + 1)}>{t('console.next')}</Button>
            </div>
          )}
        </>
      )}

      {reporting && (
        <ReportDialog open onOpenChange={(o) => !o && setReporting(null)} subject={{ reviewId: reporting.id }} reasons={reviewReasons}
          title={t('trust.reportReview')} hint={t('trust.reportReviewHint')} />
      )}
    </div>
  )
}
