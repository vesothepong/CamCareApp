import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Flag, ShieldAlert } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { PageHeader } from '@/components/layout/PageHeader'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { ChoiceCard } from '@/components/ui/choice'
import { Dialog } from '@/components/ui/dialog'
import { EmptyState, ErrorState, Skeleton } from '@/components/ui/states'
import { Spinner } from '@/components/ui/spinner'
import { StatusPill } from '@/components/ui/status-pill'
import { TextareaField } from '@/components/ui/textarea'
import { day, time, type Language } from '@/lib/format'
import { trustApi, type AdminReport, type ReportOutcome } from '@/lib/trust'
import { cn } from '@/lib/utils'
import { Pager, SearchBox, useListFilter } from '../console/ListParts'

const tabs = ['open', 'closed'] as const
const maxNote = 500

/** /admin/reports: reports between customers and providers. Open ones first, safety reports at the top. */
export function AdminReportsPage() {
  const { t } = useTranslation()
  const [filter, update] = useListFilter()
  const status = filter.status || 'open'
  const key = ['admin', 'reports', { ...filter, status }]
  const list = useQuery({ queryKey: key, queryFn: () => trustApi.adminReports({ ...filter, status }), placeholderData: keepPreviousData })
  const [deciding, setDeciding] = useState<AdminReport | null>(null)

  return (
    <div>
      <PageHeader title={t('nav.reports')} description={t('adminTrust.reportsDescription')} />
      <div role="tablist" aria-label={t('adminTrust.reportTabs')} className="mb-3 flex gap-1 rounded-full bg-neutral-tint p-1 sm:w-fit">
        {tabs.map((tab) => (
          <button key={tab} role="tab" type="button" aria-selected={status === tab} onClick={() => update({ status: tab })}
            className={cn('min-h-10 rounded-full px-4 text-[14px] font-medium transition-colors', status === tab ? 'bg-surface text-primary-dark shadow-sm' : 'text-muted hover:text-ink')}>
            {t(`adminTrust.tabs.${tab}`)}
          </button>
        ))}
      </div>
      <div className="mb-4 flex"><SearchBox value={filter.q ?? ''} label={t('adminTrust.searchReports')} onSearch={(q) => update({ q })} /></div>

      {list.isPending ? (
        <div className="flex flex-col gap-3">{[0, 1, 2].map((i) => <Skeleton key={i} className="h-36" />)}</div>
      ) : list.isError ? (
        <Card><ErrorState message={list.error.message} onRetry={() => void list.refetch()} /></Card>
      ) : list.data.items.length === 0 ? (
        <Card><EmptyState icon={Flag} title={t('adminTrust.noReports')} body={t(status === 'open' ? 'adminTrust.noReportsOpen' : 'console.noResultsBody')} /></Card>
      ) : (
        <div className={cn('transition-opacity', list.isPlaceholderData && 'opacity-60')}>
          <ul className="flex flex-col gap-3">
            {list.data.items.map((r) => <li key={r.id}><ReportCard report={r} onDecide={() => setDeciding(r)} /></li>)}
          </ul>
          <Card className="mt-3"><Pager page={list.data.page} pageSize={list.data.pageSize} total={list.data.total} onPage={(page) => update({ page })} /></Card>
        </div>
      )}

      {deciding && <DecideDialog report={deciding} onClose={() => setDeciding(null)} />}
    </div>
  )
}

function ReportCard({ report: r, onDecide }: { report: AdminReport; onDecide: () => void }) {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const urgent = r.status === 'open' && r.reason === 'unsafe'
  return (
    <Card className={cn('p-4 sm:p-5', urgent && 'border-danger/50 bg-danger-tint/30')}>
      <div className="flex flex-wrap items-center gap-2">
        {urgent && <ShieldAlert aria-hidden className="size-5 text-danger" />}
        <h2 className="text-[16px] font-semibold text-ink">{t(`trust.reasons.${r.reason}`)}</h2>
        {r.status === 'closed' && r.outcome && <StatusPill kind={r.outcome === 'no_action' ? 'ended' : 'done'}>{t(`adminTrust.outcomeDone.${r.outcome}`)}</StatusPill>}
        <span className="ml-auto text-[13px] text-muted">{day(r.createdAt, language)}, {time(r.createdAt, language)}</span>
      </div>
      <p className="mt-1.5 text-[15px] text-ink">
        {t(r.reporterIsProvider ? 'adminTrust.providerReported' : 'adminTrust.customerReported', { reporter: r.reporterName, reported: r.reportedName })}
        {r.reportedStatus === 'suspended' && <> <StatusPill kind="problem">{t('console.user.suspended')}</StatusPill></>}
      </p>
      {r.details && <p className="mt-2 whitespace-pre-line rounded-[var(--radius-control)] bg-neutral-tint px-3 py-2 text-[15px] text-ink">{r.details}</p>}
      {r.reviewId && (
        <blockquote className="mt-2 border-l-4 border-border pl-3 text-[14px] text-ink">
          <span className="font-medium">{t('adminTrust.reviewStars', { count: r.reviewRating ?? 0 })}</span>
          {r.reviewComment && <> “{r.reviewComment}”</>}
          {r.reviewHidden && <span className="ml-2 text-muted">({t('adminTrust.hiddenNow')})</span>}
        </blockquote>
      )}
      <ul className="mt-3 flex flex-wrap gap-x-4 gap-y-1 text-[13px] text-muted">
        <li><Link className="font-medium text-primary-dark underline-offset-4 hover:underline" to={`/admin/bookings?q=${encodeURIComponent(r.bookingCode)}`}>{r.bookingCode}</Link></li>
        <li className={cn(r.otherReportsAgainst > 0 && 'font-medium text-warning')}>{t('adminTrust.otherReports', { count: r.otherReportsAgainst, name: r.reportedName })}</li>
        {r.actionsAgainst > 0 && <li className="font-medium text-danger">{t('adminTrust.actions', { count: r.actionsAgainst })}</li>}
      </ul>
      {r.status === 'closed' ? (
        r.decisionNote && <p className="mt-3 text-[14px] text-muted">{t('adminTrust.note')}: {r.decisionNote}{r.decidedAt && ` · ${day(r.decidedAt, language)}`}</p>
      ) : (
        <div className="mt-4"><Button onClick={onDecide}>{t('adminTrust.decide')}</Button></div>
      )}
    </Card>
  )
}

function DecideDialog({ report, onClose }: { report: AdminReport; onClose: () => void }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const outcomes: ReportOutcome[] = report.reviewId ? ['no_action', 'review_hidden', 'warned', 'suspended'] : ['no_action', 'warned', 'suspended']
  const [outcome, setOutcome] = useState<ReportOutcome | null>(null)
  const [note, setNote] = useState('')
  const [tried, setTried] = useState(false)
  const noteOk = note.trim().length >= 3
  const decide = useMutation({
    mutationFn: () => trustApi.decide(report.id, outcome!, note.trim()),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['admin'] })
      onClose()
    },
  })

  return (
    <Dialog open onOpenChange={(o) => !o && onClose()} title={t('adminTrust.decideTitle')} description={t(`trust.reasons.${report.reason}`) + ' · ' + report.bookingCode}
      footer={<>
        <Button variant="ghost" onClick={onClose}>{t('common.cancel')}</Button>
        <Button variant={outcome === 'suspended' ? 'danger' : 'primary'} disabled={decide.isPending}
          onClick={() => { setTried(true); if (outcome && noteOk) decide.mutate() }}>
          {decide.isPending && <Spinner />}{t('adminTrust.closeReport')}
        </Button>
      </>}>
      <div className="flex flex-col gap-4">
        <fieldset className="flex flex-col gap-2">
          <legend className="mb-2 text-[15px] font-semibold text-ink">{t('adminTrust.whatToDo')}</legend>
          {outcomes.map((o) => (
            <ChoiceCard key={o} type="radio" name="outcome" checked={outcome === o} onChange={() => setOutcome(o)}
              title={t(`adminTrust.outcomes.${o}`, { name: report.reportedName })} description={t(`adminTrust.outcomeHints.${o}`)} />
          ))}
          {tried && !outcome && <p role="alert" className="text-[14px] text-danger">{t('adminTrust.chooseOutcome')}</p>}
        </fieldset>
        <TextareaField label={t('adminTrust.note')} hint={t('adminTrust.noteHint')} value={note} onChange={(e) => setNote(e.target.value)}
          maxLength={maxNote} rows={3} error={tried && !noteOk ? t('adminTrust.noteNeeded') : null} />
        {decide.error && <p role="alert" className="text-[14px] text-danger">{decide.error.message}</p>}
      </div>
    </Dialog>
  )
}
