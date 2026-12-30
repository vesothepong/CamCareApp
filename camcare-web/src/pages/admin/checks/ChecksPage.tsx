import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertTriangle, ShieldCheck } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { PageHeader } from '@/components/layout/PageHeader'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Dialog } from '@/components/ui/dialog'
import { ProofPhoto } from '@/components/ui/proof-photo'
import { Spinner } from '@/components/ui/spinner'
import { EmptyState, ErrorState, Skeleton } from '@/components/ui/states'
import { StatusPill } from '@/components/ui/status-pill'
import { TextareaField } from '@/components/ui/textarea'
import { consoleApi } from '@/lib/admin'
import { checksApi, checksKey, maxCheckNote, minCheckNote, partsPercent, type ProviderCheck, type ProviderMark, type WarningSign } from '@/lib/checks'
import { day, money, type Language } from '@/lib/format'

/**
 * /admin/checks: providers to look at. Paused ones come first: new customers can't find them until an admin has checked.
 * Then providers whose numbers look unusual; that proves nothing, so nothing has happened to them yet.
 */
export function ChecksPage() {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const list = useQuery({ queryKey: checksKey, queryFn: checksApi.list })
  const paused = (list.data ?? []).filter((p) => p.pausedAt)
  const signs = (list.data ?? []).filter((p) => !p.pausedAt)

  return (
    <div>
      <PageHeader title={t('nav.checks')} description={t('checks.description')} />
      {list.isPending ? (
        <div className="flex flex-col gap-3">{[0, 1].map((i) => <Skeleton key={i} className="h-44" />)}</div>
      ) : list.isError ? (
        <Card><ErrorState message={list.error.message} onRetry={() => void list.refetch()} /></Card>
      ) : list.data.length === 0 ? (
        <Card><EmptyState icon={ShieldCheck} title={t('checks.empty')} body={t('checks.emptyBody')} /></Card>
      ) : (
        <div className="flex flex-col gap-8">
          {paused.length > 0 && <Group id="paused" list={paused} language={language} />}
          {signs.length > 0 && <Group id="signs" list={signs} language={language} />}
        </div>
      )}
    </div>
  )
}

function Group({ id, list, language }: { id: 'paused' | 'signs'; list: ProviderCheck[]; language: Language }) {
  const { t } = useTranslation()
  return (
    <section aria-labelledby={`checks-${id}`}>
      <h2 id={`checks-${id}`} className="text-[17px] font-semibold text-ink">{t(`checks.${id}`)}</h2>
      <p className="mb-3 text-[14px] text-muted">{t(`checks.${id}Help`)}</p>
      <ul className="flex flex-col gap-3">
        {list.map((p) => <li key={p.providerId}><CheckCard provider={p} language={language} /></li>)}
      </ul>
    </section>
  )
}

function CheckCard({ provider: p, language }: { provider: ProviderCheck; language: Language }) {
  const { t } = useTranslation()
  const [dialog, setDialog] = useState<'checked' | 'suspend' | null>(null)
  return (
    <Card className="p-5 sm:p-6">
      <div className="flex flex-wrap items-start justify-between gap-2">
        <h3 className="text-[17px] font-semibold text-ink">{p.businessName}</h3>
        {p.pausedAt && <StatusPill kind="problem">{t('checks.pausedSince', { day: day(p.pausedAt, language) })}</StatusPill>}
      </div>

      {p.signs.length > 0 && (
        <ul aria-label={t('checks.signs')} className="mt-3 flex flex-col gap-2">
          {p.signs.map((s) => (
            <li key={`${s.kind}-${s.category}`} className="flex items-start gap-2 text-[15px] text-ink">
              <AlertTriangle aria-hidden className="mt-0.5 size-4.5 shrink-0 text-warning" />{signText(s)}
            </li>
          ))}
        </ul>
      )}
      {p.marks.length > 0 && <Marks marks={p.marks} language={language} className="mt-3" />}
      {p.receipts.length > 0 && (
        <div className="mt-4">
          <h4 className="text-[14px] font-medium text-ink">{t('checks.receipts')}</h4>
          <ul className="flex flex-wrap gap-3">
            {p.receipts.map((r, i) => <li key={`${r.bookingId}-${i}`}><ProofPhoto url={r.url} label={t('checks.receiptOf', { code: r.bookingCode })} /></li>)}
          </ul>
        </div>
      )}

      <div className="mt-5 flex flex-col gap-2 sm:flex-row sm:flex-wrap sm:items-center">
        <Button onClick={() => setDialog('checked')}>{t(p.pausedAt ? 'checks.showAgain' : 'checks.allFine')}</Button>
        <Button variant="ghost" className="text-danger hover:bg-danger-tint" onClick={() => setDialog('suspend')}>{t('checks.suspend')}</Button>
        {([['seePhone', 'users'], ['seeBookings', 'bookings']] as const).map(([label, page]) => (
          <Link key={page} to={`/admin/${page}?q=${encodeURIComponent(p.businessName)}`}
            className="inline-flex min-h-11 items-center justify-center px-2 text-[15px] font-medium text-primary-dark hover:underline">
            {t(`checks.${label}`)}
          </Link>
        ))}
      </div>
      {dialog === 'checked' && <CheckedDialog provider={p} onClose={() => setDialog(null)} />}
      {dialog === 'suspend' && <SuspendDialog provider={p} onClose={() => setDialog(null)} />}
    </Card>
  )

  function signText(s: WarningSign) {
    return t(`checks.sign.${s.kind}`, {
      count: s.count, of: s.of ?? 0, percent: partsPercent(s), category: s.category ?? '',
      value: money(s.value ?? 0, 'USD', language), typical: money(s.typical ?? 0, 'USD', language),
    })
  }
}

/** The marks with their job, day, reason and words. Shared by the admin's page and the provider's own record. */
export function Marks({ marks, language, className, own }: { marks: ProviderMark[]; language: Language; className?: string; own?: boolean }) {
  const { t } = useTranslation()
  return (
    <ul aria-label={t('checks.marks')} className={`divide-y divide-border/60 rounded-[var(--radius-field)] bg-page px-4 ${className ?? ''}`}>
      {marks.map((m) => (
        <li key={m.bookingId} className="py-3">
          <p className="flex flex-wrap items-baseline justify-between gap-x-3">
            <span className="text-[15px] font-medium text-ink">{t(`checks.${own ? 'yourReason' : 'reason'}.${m.reason}`)}{m.points > 1 && ` (${t('checks.points', { count: m.points })})`}</span>
            <span className="text-[13px] text-muted">
              {own ? <Link to={`/provider/bookings/${m.bookingId}`} className="font-medium text-primary-dark hover:underline">{m.bookingCode}</Link> : m.bookingCode}, {day(m.createdAt, language)}
            </span>
          </p>
          {m.details && m.reason !== 'no_show' && <p className="text-[14px] break-words text-ink">{m.details}</p>}
        </li>
      ))}
    </ul>
  )
}

function CheckedDialog({ provider, onClose }: { provider: ProviderCheck; onClose: () => void }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const [note, setNote] = useState('')
  const [tried, setTried] = useState(false)
  const ok = note.trim().length >= minCheckNote
  const save = useMutation({
    mutationFn: () => checksApi.checked(provider.providerId, note.trim()),
    onSuccess: (list) => {
      queryClient.setQueryData(checksKey, list)
      void queryClient.invalidateQueries({ queryKey: ['admin', 'overview'] })
      onClose()
    },
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()} title={t(provider.pausedAt ? 'checks.showTitle' : 'checks.fineTitle', { name: provider.businessName })}
      description={t(provider.pausedAt ? 'checks.showBody' : 'checks.fineBody')}
      footer={<>
        <Button variant="ghost" onClick={onClose}>{t('common.cancel')}</Button>
        <Button disabled={save.isPending} onClick={() => { setTried(true); if (ok) save.mutate() }}>{save.isPending && <Spinner />}{t(provider.pausedAt ? 'checks.showAgain' : 'checks.allFine')}</Button>
      </>}>
      <TextareaField label={t('checks.note')} hint={t('checks.noteHint')} value={note} maxLength={maxCheckNote} rows={3}
        onChange={(e) => setNote(e.target.value)} error={(tried && !ok ? t('checks.noteNeeded') : null) ?? save.error?.message ?? null} />
    </Dialog>
  )
}

function SuspendDialog({ provider, onClose }: { provider: ProviderCheck; onClose: () => void }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const suspend = useMutation({
    mutationFn: () => consoleApi.setUserStatus(provider.providerId, true),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['admin'] })
      onClose()
    },
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()} title={t('console.suspendTitle', { name: provider.businessName })} description={t('console.suspendProviderBody')}
      footer={<>
        <Button variant="ghost" onClick={onClose}>{t('common.cancel')}</Button>
        <Button variant="danger" disabled={suspend.isPending} onClick={() => suspend.mutate()}>{suspend.isPending && <Spinner />}{t('console.suspend')}</Button>
      </>}>
      {suspend.error && <p role="alert" className="text-[14px] text-danger">{suspend.error.message}</p>}
    </Dialog>
  )
}
