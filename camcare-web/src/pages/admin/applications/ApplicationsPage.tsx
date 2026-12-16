import { useQuery } from '@tanstack/react-query'
import { BadgeCheck, Building2, ChevronRight, FileText, User } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { PageHeader } from '@/components/layout/PageHeader'
import { Card } from '@/components/ui/card'
import { EmptyState, ErrorState, Skeleton } from '@/components/ui/states'
import { adminApi, pendingKey, waitingDays } from '@/lib/admin'
import { day, type Language } from '@/lib/format'
import { cn } from '@/lib/utils'

/** /admin/applications: the queue of applications waiting for a decision, oldest first. */
export function ApplicationsPage() {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const pending = useQuery({ queryKey: pendingKey, queryFn: adminApi.pendingApplications, refetchInterval: 60_000 })

  return (
    <div>
      <PageHeader title={t('review.title')} description={t('review.description')} />
      {pending.isPending ? (
        <div className="flex flex-col gap-2">{[0, 1, 2].map((i) => <Skeleton key={i} className="h-20" />)}</div>
      ) : pending.isError ? (
        <Card><ErrorState message={pending.error.message} onRetry={() => void pending.refetch()} /></Card>
      ) : pending.data.length === 0 ? (
        <Card><EmptyState icon={BadgeCheck} title={t('review.empty')} body={t('review.emptyBody')} /></Card>
      ) : (
        <Card>
          <p className="border-b border-border/60 px-4 py-3 text-[14px] text-muted sm:px-5">{t('review.waiting', { count: pending.data.length })}</p>
          <ul className="divide-y divide-border/60">
            {pending.data.map((a) => {
              const days = waitingDays(a.submittedAt)
              const late = days >= 2
              const Icon = a.type === 'company' ? Building2 : User
              return (
                <li key={a.providerId}>
                  <Link to={`/admin/applications/${a.providerId}`} className="flex min-h-18 items-center gap-3 px-4 py-3 hover:bg-page sm:px-5">
                    <span aria-hidden className="grid size-11 shrink-0 place-items-center rounded-full bg-primary-tint text-primary-dark"><Icon className="size-5" /></span>
                    <span className="min-w-0 flex-1">
                      <span className="block truncate text-[15px] font-semibold text-ink">{a.businessName}</span>
                      <span className="flex flex-wrap items-center gap-x-2 text-[13px] text-muted">
                        <span>{t(`apply.${a.type}`)}</span>
                        <span aria-hidden>·</span>
                        <span className="inline-flex items-center gap-1"><FileText aria-hidden className="size-3.5" />{t('review.documents', { count: a.documentCount })}</span>
                        <span aria-hidden>·</span>
                        <span>{t('review.sent', { day: day(a.submittedAt, language) })}</span>
                      </span>
                    </span>
                    <span className={cn('shrink-0 rounded-full px-2.5 py-1 text-[12px] font-semibold', late ? 'bg-warning-tint text-warning' : 'bg-neutral-tint text-muted')}>
                      {days === 0 ? t('review.today') : t('review.days', { count: days })}
                    </span>
                    <ChevronRight aria-hidden className="size-5 shrink-0 text-muted" />
                  </Link>
                </li>
              )
            })}
          </ul>
        </Card>
      )}
    </div>
  )
}
