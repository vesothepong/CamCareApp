import { ChevronDown } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { StatusPill, type PillKind } from '@/components/ui/status-pill'
import type { Quotation, QuotationStatus, QuotationVersion } from '@/lib/bookings'
import { day, money, time, type Language } from '@/lib/format'
import { cn } from '@/lib/utils'

const pill: Record<QuotationStatus, PillKind> = {
  pending: 'waiting', accepted: 'done', revision_requested: 'active', rejected: 'problem', expired: 'ended', superseded: 'ended',
}

/** The quotation on the booking page: the latest version in full, earlier ones folded away. */
export function QuotationSummary({ quotation }: { quotation: Quotation }) {
  const { t } = useTranslation()
  const versions = [...quotation.versions].sort((a, b) => b.versionNo - a.versionNo)
  const [latest, ...earlier] = versions
  return (
    <div className="flex flex-col gap-3">
      <VersionCard version={latest} />
      {earlier.length > 0 && (
        <details className="group rounded-[var(--radius-control)] border border-border/70 bg-surface">
          <summary className="flex min-h-11 cursor-pointer list-none items-center justify-between gap-2 px-4 text-[14px] font-medium text-primary-dark">
            {t('quotation.earlier', { n: earlier.length })}
            <ChevronDown aria-hidden className="size-4 transition-transform group-open:rotate-180" />
          </summary>
          <div className="flex flex-col gap-3 p-3 pt-0">
            {earlier.map((v) => <VersionCard key={v.id} version={v} muted />)}
          </div>
        </details>
      )}
    </div>
  )
}

export function VersionCard({ version, muted }: { version: QuotationVersion; muted?: boolean }) {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  return (
    <section aria-label={t('quotation.versionTitle', { n: version.versionNo })}
      className={cn('rounded-[var(--radius-control)] border border-border/70 bg-surface p-4', muted && 'opacity-80')}>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 className="text-[15px] font-semibold text-ink">{t('quotation.versionTitle', { n: version.versionNo })}</h3>
        <StatusPill kind={pill[version.status]}>{t(`quotation.statuses.${version.status}`)}</StatusPill>
      </div>
      <table className="mt-3 w-full text-[14px]">
        <caption className="sr-only">{t('quotation.lines')}</caption>
        <thead className="sr-only">
          <tr><th>{t('quotation.description')}</th><th>{t('quotation.amount')}</th></tr>
        </thead>
        <tbody>
          {version.lines.map((line, i) => (
            <tr key={i} className="border-b border-border/50 last:border-0">
              <td className="py-2 pr-3 align-top">
                <span className="text-ink">{line.description}</span>
                <span className="block text-[12px] text-muted">
                  {t(`quotation.kinds.${line.kind}`)}
                  {line.quantity !== 1 && ` · ${line.quantity} × ${money(line.unitPrice, version.currency, language)}`}
                </span>
              </td>
              <td className="py-2 text-right align-top tabular-nums text-ink">{money(line.amount, version.currency, language)}</td>
            </tr>
          ))}
        </tbody>
        <tfoot>
          <tr>
            <th scope="row" className="pt-3 text-left text-[15px] font-semibold text-ink">{t('quotation.total')}</th>
            <td className="pt-3 text-right text-[17px] font-semibold tabular-nums text-ink">{money(version.total, version.currency, language)}</td>
          </tr>
        </tfoot>
      </table>
      <div className="mt-3 flex flex-col gap-1 text-[13px] text-muted">
        {version.proposedStart && <p>{t('quotation.jobOn', { date: day(version.proposedStart, language), time: time(version.proposedStart, language) })}</p>}
        {version.status === 'pending' && <p>{t('quotation.validUntil', { date: day(version.validUntil, language) })}</p>}
        {version.note && <p className="text-ink">“{version.note}”</p>}
      </div>
    </section>
  )
}
