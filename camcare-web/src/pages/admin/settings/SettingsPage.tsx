import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { CalendarClock, LifeBuoy, Percent } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { PageHeader } from '@/components/layout/PageHeader'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Field } from '@/components/ui/field'
import { Spinner } from '@/components/ui/spinner'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { TextareaField } from '@/components/ui/textarea'
import { adminSettingsKey, settingsApi, type PlatformSettings } from '@/lib/account'
import { ApiError } from '@/lib/api'
import { longDate, time, type Language } from '@/lib/format'

/**
 * /admin/settings: CamCare's commission (changed here, with a reason, and kept as history), the cancellation and
 * payout rules customers and providers agreed to (shown, not changed here), and the Help contacts the apps show.
 */
export function AdminSettingsPage() {
  const { t } = useTranslation()
  const settings = useQuery({ queryKey: adminSettingsKey, queryFn: settingsApi.get })
  return (
    <div className="mx-auto max-w-3xl">
      <PageHeader title={t('adminSettings.title')} description={t('adminSettings.description')} />
      {settings.isPending ? (
        <div className="flex flex-col gap-4"><Skeleton className="h-72" /><Skeleton className="h-40" /></div>
      ) : settings.isError ? (
        <Card><ErrorState message={settings.error.message} onRetry={() => void settings.refetch()} /></Card>
      ) : (
        <div className="flex flex-col gap-5">
          <CommissionCard settings={settings.data} />
          <RulesCard settings={settings.data} />
          <SupportCard settings={settings.data} />
        </div>
      )}
    </div>
  )
}

const rateText = (rate: number) => `${Number(rate.toFixed(2))}%`

function CommissionCard({ settings }: { settings: PlatformSettings }) {
  const { t, i18n } = useTranslation()
  const language: Language = i18n.language === 'km' ? 'km' : 'en'
  const queryClient = useQueryClient()
  const [rate, setRate] = useState('')
  const [note, setNote] = useState('')
  const change = useMutation({
    mutationFn: () => settingsApi.setCommission(Number(rate), note.trim()),
    onSuccess: (next) => {
      queryClient.setQueryData(adminSettingsKey, next)
      setRate('')
      setNote('')
    },
  })
  const fieldError = (code: string) => (change.error instanceof ApiError && change.error.code === code ? change.error.message : null)
  const other = change.error instanceof ApiError && !['settings.rate', 'settings.note'].includes(change.error.code) ? change.error.message : null
  const parsed = Number(rate)
  const ready = rate.trim() !== '' && Number.isFinite(parsed) && parsed !== settings.commissionRate && note.trim().length >= 3

  return (
    <Card className="p-5 sm:p-6">
      <h2 className="flex items-center gap-2 text-[17px] font-semibold text-ink"><Percent aria-hidden className="size-5 text-primary" />{t('adminSettings.commission')}</h2>
      <p className="mt-3 text-[40px] font-semibold leading-none tabular-nums text-ink">{rateText(settings.commissionRate)}</p>
      <p className="mt-2 text-[14px] text-muted">
        {settings.commissionSince ? t('adminSettings.since', { day: longDate(settings.commissionSince, language) }) : t('adminSettings.launchRate')}
      </p>
      <p className="mt-3 text-[14px] text-ink">{t('adminSettings.commissionHelp')}</p>

      <form className="mt-5 flex flex-col gap-3 border-t border-border/70 pt-5" onSubmit={(e) => { e.preventDefault(); if (ready) change.mutate() }}>
        <h3 className="text-[15px] font-semibold text-ink">{t('adminSettings.changeTitle')}</h3>
        <Field className="max-w-48" label={t('adminSettings.newRate')} hint={t('adminSettings.newRateHint')} inputMode="decimal"
          value={rate} onChange={(e) => setRate(e.target.value)} error={fieldError('settings.rate')} />
        <TextareaField label={t('adminSettings.reason')} hint={t('adminSettings.reasonHint')} rows={2} maxLength={300} count
          value={note} onChange={(e) => setNote(e.target.value)} error={fieldError('settings.note')} />
        {other && <p role="alert" className="text-[14px] font-medium text-danger">{other}</p>}
        <div><Button type="submit" disabled={!ready || change.isPending}>{change.isPending && <Spinner />}{t('adminSettings.change')}</Button></div>
      </form>

      {settings.commissionHistory.length > 0 && (
        <div className="mt-6 border-t border-border/70 pt-5">
          <h3 className="text-[15px] font-semibold text-ink">{t('adminSettings.history')}</h3>
          <ol className="mt-2 flex flex-col divide-y divide-border/60">
            {settings.commissionHistory.map((c) => (
              <li key={c.since} className="flex gap-4 py-3">
                <span className="w-16 shrink-0 text-[16px] font-semibold tabular-nums text-ink">{rateText(c.ratePercent)}</span>
                <span className="min-w-0">
                  <span className="block text-[14px] text-ink">{c.note ?? t('adminSettings.noNote')}</span>
                  <span className="block text-[13px] text-muted">
                    {t('adminSettings.changedOn', { day: longDate(c.since, language), time: time(c.since, language) })}
                    {c.changedBy && ` ${t('adminSettings.changedBy', { name: c.changedBy })}`}
                  </span>
                </span>
              </li>
            ))}
          </ol>
        </div>
      )}
    </Card>
  )
}

function RulesCard({ settings }: { settings: PlatformSettings }) {
  const { t } = useTranslation()
  const rules = [
    t('adminSettings.freeCancel', { hours: settings.freeCancelHours }),
    t('adminSettings.lateFee', { percent: settings.lateCancelFeePercent }),
    t('adminSettings.payoutDay', { schedule: settings.payoutSchedule }),
  ]
  return (
    <Card className="p-5 sm:p-6">
      <h2 className="flex items-center gap-2 text-[17px] font-semibold text-ink"><CalendarClock aria-hidden className="size-5 text-primary" />{t('adminSettings.rules')}</h2>
      <ul className="mt-3 flex list-disc flex-col gap-1.5 pl-5 text-[15px] text-ink">{rules.map((r) => <li key={r}>{r}</li>)}</ul>
      <p className="mt-3 text-[13px] text-muted">{t('adminSettings.rulesNote')}</p>
    </Card>
  )
}

function SupportCard({ settings }: { settings: PlatformSettings }) {
  const { t } = useTranslation()
  const s = settings.support
  return (
    <Card className="p-5 sm:p-6">
      <h2 className="flex items-center gap-2 text-[17px] font-semibold text-ink"><LifeBuoy aria-hidden className="size-5 text-primary" />{t('adminSettings.support')}</h2>
      {s.available ? (
        <dl className="mt-3 grid gap-3 sm:grid-cols-3">
          <div><dt className="text-[13px] text-muted">{t('help.telegram')}</dt><dd className="text-[15px] font-medium text-ink">{s.telegram ? `@${s.telegram}` : '—'}</dd></div>
          <div><dt className="text-[13px] text-muted">{t('help.email')}</dt><dd className="break-all text-[15px] font-medium text-ink">{s.email ?? '—'}</dd></div>
          <div><dt className="text-[13px] text-muted">{t('help.hours')}</dt><dd className="text-[15px] font-medium text-ink">{s.hours ?? '—'}</dd></div>
        </dl>
      ) : (
        <p className="mt-3 text-[15px] text-ink">{t('adminSettings.supportMissing')}</p>
      )}
      <p className="mt-3 text-[13px] text-muted">{t('adminSettings.supportNote')}</p>
    </Card>
  )
}
