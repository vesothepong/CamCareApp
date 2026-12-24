import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { BadgeCheck, Building2, ChevronRight, FileText, SearchX, User } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { PageHeader } from '@/components/layout/PageHeader'
import { Card } from '@/components/ui/card'
import { EmptyState, ErrorState, Skeleton } from '@/components/ui/states'
import { StatusPill } from '@/components/ui/status-pill'
import { adminApi, decidedKey, pendingKey, waitingDays, type ListFilter } from '@/lib/admin'
import { day, type Language } from '@/lib/format'
import type { ProviderType } from '@/lib/provider'
import { cn } from '@/lib/utils'
import { Pager, SearchBox, useListFilter } from '../console/ListParts'

const tabs = ['waiting', 'approved', 'rejected'] as const

/** /admin/applications: the queue waiting for a decision, and tabs with what was approved or rejected before. */
export function ApplicationsPage() {
  const { t } = useTranslation()
  const [filter, update] = useListFilter()
  const tab = filter.status === 'approved' || filter.status === 'rejected' ? filter.status : 'waiting'

  return (
    <div>
      <PageHeader title={t('review.title')} description={t('review.description')} />
      <div role="tablist" aria-label={t('review.tabsLabel')} className="mb-4 flex gap-1 overflow-x-auto rounded-full bg-neutral-tint p-1 sm:w-fit">
        {tabs.map((x) => (
          <button key={x} role="tab" type="button" aria-selected={tab === x} onClick={() => update({ status: x === 'waiting' ? '' : x, q: '' })}
            className={cn('min-h-10 flex-1 shrink-0 rounded-full px-4 text-[14px] font-medium transition-colors sm:flex-none',
              tab === x ? 'bg-surface text-primary-dark shadow-sm' : 'text-muted hover:text-ink')}>
            {t(`review.tabs.${x}`)}
          </button>
        ))}
      </div>
      {tab === 'waiting' ? <WaitingList /> : <DecidedList filter={{ ...filter, status: tab }} update={update} />}
    </div>
  )
}

function TypeIcon({ type }: { type: ProviderType }) {
  const Icon = type === 'company' ? Building2 : User
  return <span aria-hidden className="grid size-11 shrink-0 place-items-center rounded-full bg-primary-tint text-primary-dark"><Icon className="size-5" /></span>
}

/** Approved or rejected applications, the latest decision first. */
function DecidedList({ filter, update }: { filter: ListFilter; update: (next: Partial<ListFilter>) => void }) {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const list = useQuery({ queryKey: [...decidedKey, filter], queryFn: () => adminApi.decidedApplications(filter), placeholderData: keepPreviousData })
  const rejected = filter.status === 'rejected'

  return (
    <>
      <div className="mb-4 flex"><SearchBox value={filter.q ?? ''} label={t('review.search')} onSearch={(q) => update({ q })} /></div>
      {list.isPending ? (
        <div className="flex flex-col gap-2">{[0, 1, 2].map((i) => <Skeleton key={i} className="h-20" />)}</div>
      ) : list.isError ? (
        <Card><ErrorState message={list.error.message} onRetry={() => void list.refetch()} /></Card>
      ) : list.data.items.length === 0 ? (
        <Card>
          {filter.q
            ? <EmptyState icon={SearchX} title={t('review.noMatch')} body={t('review.noMatchBody')} />
            : <EmptyState icon={BadgeCheck} title={t(rejected ? 'review.noRejected' : 'review.noApproved')} body={t('review.decidedEmptyBody')} />}
        </Card>
      ) : (
        <Card className={cn('overflow-hidden transition-opacity', list.isPlaceholderData && 'opacity-60')}>
          <ul className="divide-y divide-border/60">
            {list.data.items.map((a) => (
              <li key={a.providerId}>
                <Link to={`/admin/applications/${a.providerId}`} className="flex min-h-18 items-center gap-3 px-4 py-3 hover:bg-page sm:px-5">
                  <TypeIcon type={a.type} />
                  <span className="min-w-0 flex-1">
                    <span className="block truncate text-[15px] font-semibold text-ink">{a.businessName}</span>
                    <span className="block text-[13px] text-muted">
                      {a.decidedAt && t(a.decidedBy ? 'review.decidedBy' : 'review.decidedOn', { day: day(a.decidedAt, language), name: a.decidedBy })}
                    </span>
                    {rejected && a.note && <span className="mt-0.5 line-clamp-1 block text-[13px] text-ink">{a.note}</span>}
                  </span>
                  <StatusPill kind={a.status === 'verified' ? 'done' : 'problem'} className="shrink-0">{t(`review.status.${a.status}`)}</StatusPill>
                  <ChevronRight aria-hidden className="size-5 shrink-0 text-muted" />
                </Link>
              </li>
            ))}
          </ul>
          <Pager page={list.data.page} pageSize={list.data.pageSize} total={list.data.total} onPage={(page) => update({ page })} />
        </Card>
      )}
    </>
  )
}

/** The queue, oldest first. */
function WaitingList() {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const pending = useQuery({ queryKey: pendingKey, queryFn: adminApi.pendingApplications, refetchInterval: 60_000 })

  return (
    <>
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
              return (
                <li key={a.providerId}>
                  <Link to={`/admin/applications/${a.providerId}`} className="flex min-h-18 items-center gap-3 px-4 py-3 hover:bg-page sm:px-5">
                    <TypeIcon type={a.type} />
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
    </>
  )
}
