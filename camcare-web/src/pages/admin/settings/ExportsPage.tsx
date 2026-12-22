import { useMutation } from '@tanstack/react-query'
import { Banknote, CheckCircle2, ClipboardList, Download, Landmark } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { PageHeader } from '@/components/layout/PageHeader'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Field } from '@/components/ui/field'
import { Spinner } from '@/components/ui/spinner'
import { downloadExport, type ExportKind } from '@/lib/account'
import { apiDate } from '@/lib/format'

/**
 * /admin/exports: CSV files for the bank and the books. Payouts due lists every provider to pay on payout day, with
 * their full account; payouts made and completed bookings cover a range of Phnom Penh days, at most a year.
 */
export function AdminExportsPage() {
  const { t } = useTranslation()
  return (
    <div className="mx-auto max-w-3xl">
      <PageHeader title={t('exports.title')} description={t('exports.description')} />
      <div className="flex flex-col gap-5">
        <ExportCard kind="payouts-due" icon={Landmark} />
        <ExportCard kind="payouts" icon={Banknote} ranged />
        <ExportCard kind="bookings" icon={ClipboardList} ranged />
        <p className="text-[13px] text-muted">{t('exports.privacy')}</p>
      </div>
    </div>
  )
}

/** The first of the last n Phnom Penh days, today included (the server's default range too). */
function lastDays(n: number) {
  return apiDate(new Date(Date.now() - (n - 1) * 864e5))
}

const keyFor: Record<ExportKind, string> = { 'payouts-due': 'payoutsDue', payouts: 'payouts', bookings: 'bookings' }

function ExportCard({ kind, icon: Icon, ranged }: { kind: ExportKind; icon: React.ComponentType<{ className?: string }>; ranged?: boolean }) {
  const { t } = useTranslation()
  const [today] = useState(() => apiDate(new Date()))
  const [from, setFrom] = useState(() => lastDays(30))
  const [to, setTo] = useState(today)
  const key = keyFor[kind]
  const run = useMutation({ mutationFn: () => downloadExport(kind, ranged ? { from, to } : undefined) })
  const backwards = ranged && from > to

  return (
    <Card className="p-5 sm:p-6">
      <h2 className="flex items-center gap-2 text-[17px] font-semibold text-ink"><Icon aria-hidden className="size-5 text-primary" />{t(`exports.${key}`)}</h2>
      <p className="mt-1.5 text-[14px] text-muted">{t(`exports.${key}Help`)}</p>
      <form className="mt-4 flex flex-col gap-3" onSubmit={(e) => { e.preventDefault(); if (!backwards) run.mutate() }}>
        {ranged && (
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label={t('exports.from')} type="date" value={from} max={today} onChange={(e) => setFrom(e.target.value)} />
            <Field label={t('exports.to')} type="date" value={to} max={today} onChange={(e) => setTo(e.target.value)}
              error={backwards ? t('exports.backwards') : null} />
          </div>
        )}
        <div className="flex flex-wrap items-center gap-3">
          <Button type="submit" variant={kind === 'payouts-due' ? 'primary' : 'secondary'} disabled={run.isPending || backwards}>
            {run.isPending ? <Spinner /> : <Download aria-hidden />}{t('exports.download')}
          </Button>
          <span role="status" className="inline-flex items-center gap-1 text-[14px] text-success">
            {run.isSuccess && <><CheckCircle2 aria-hidden className="size-4" />{t('exports.saved', { name: run.data })}</>}
          </span>
        </div>
        {run.isError && <p role="alert" className="text-[14px] font-medium text-danger">{run.error.message}</p>}
      </form>
    </Card>
  )
}
