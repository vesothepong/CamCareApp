import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Banknote, CalendarDays, Clock, Info, Landmark, Pencil, QrCode } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { ChoiceCard } from '@/components/ui/choice'
import { Dialog } from '@/components/ui/dialog'
import { Field } from '@/components/ui/field'
import { KhqrCard } from '@/components/ui/khqr-card'
import { Spinner } from '@/components/ui/spinner'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { ApiError } from '@/lib/api'
import { longDate, money, type Language } from '@/lib/format'
import { khqrOwner, readQr } from '@/lib/khqr'
import { moneyApi, payoutBanks, type PayoutAccountType, type ProviderPayouts } from '@/lib/money'

const payoutsKey = ['payouts'] as const

/**
 * The top of the earnings page: what CamCare will pay out on Monday, where it goes, and what was paid before.
 * Without a payout account the provider is asked to add one first.
 */
export function PayoutsSection({ language }: { language: Language }) {
  const { t } = useTranslation()
  const payouts = useQuery({ queryKey: payoutsKey, queryFn: moneyApi.payouts })
  const [editing, setEditing] = useState(false)
  const [showAll, setShowAll] = useState(false)

  if (payouts.isPending) return <Skeleton className="h-40" />
  if (payouts.isError) return <Card><ErrorState message={payouts.error.message} onRetry={() => void payouts.refetch()} /></Card>

  const data = payouts.data
  const balances = data.balances.length > 0 ? data.balances : [{ currency: 'USD', earned: 0, paidOut: 0, available: 0, clearing: 0, owed: 0 }]

  return (
    <section aria-label={t('payouts.title')} className="flex flex-col gap-3">
      <Card className="p-4 sm:p-5">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <div className="flex gap-3.5">
            <span aria-hidden className="grid size-11 shrink-0 place-items-center rounded-full bg-primary-tint text-primary"><Banknote className="size-5" /></span>
            <div>
              <h2 className="text-[14px] font-medium text-muted">{t('payouts.available')}</h2>
              {balances.map((b) => (
                <p key={b.currency} className="text-[24px] font-semibold leading-tight text-ink tabular-nums">{money(b.available, b.currency, language)}</p>
              ))}
              <p className="mt-1 flex items-center gap-1.5 text-[13px] text-muted">
                <CalendarDays aria-hidden className="size-4" />
                {t('payouts.next', { day: longDate(`${data.nextPayoutOn}T12:00:00+07:00`, language) })}
              </p>
            </div>
          </div>
          <dl className="sm:text-right">
            <dt className="text-[13px] text-muted">{t('payouts.paidOut')}</dt>
            {balances.map((b) => <dd key={b.currency} className="text-[16px] font-semibold text-ink tabular-nums">{money(b.paidOut, b.currency, language)}</dd>)}
          </dl>
        </div>

        {balances.filter((b) => b.clearing > 0).map((b) => (
          <p key={b.currency} className="mt-4 flex gap-2 rounded-[var(--radius-field)] bg-primary-tint/50 px-3.5 py-2.5 text-[14px] text-ink">
            <Clock aria-hidden className="mt-0.5 size-4 shrink-0 text-primary" />
            {t('payouts.clearing', { amount: money(b.clearing, b.currency, language) })}
          </p>
        ))}
        {balances.filter((b) => b.owed > 0).map((b) => (
          <p key={b.currency} className="mt-4 flex gap-2 rounded-[var(--radius-field)] bg-warning-tint px-3.5 py-2.5 text-[14px] text-ink">
            <Info aria-hidden className="mt-0.5 size-4 shrink-0 text-warning" />
            {t('payouts.owed', { amount: money(b.owed, b.currency, language) })}
          </p>
        ))}

        <div className="mt-4 flex flex-wrap items-center justify-between gap-3 border-t border-border/70 pt-4">
          {data.account ? (
            <div className="flex min-w-0 items-center gap-3">
              <Landmark aria-hidden className="size-5 shrink-0 text-primary" />
              <div className="min-w-0">
                <p className="text-[15px] font-medium text-ink">{data.account.bankName} {data.account.accountNumberMasked}</p>
                <p className="truncate text-[13px] text-muted">{data.account.accountName}</p>
              </div>
            </div>
          ) : (
            <p className="text-[14px] font-medium text-warning">{t('payouts.noAccount')}</p>
          )}
          <Button variant={data.account ? 'secondary' : 'primary'} size="sm" className="min-h-11" onClick={() => setEditing(true)}>
            {data.account ? <><Pencil aria-hidden />{t('payouts.change')}</> : t('payouts.add')}
          </Button>
        </div>
      </Card>

      {data.history.length > 0 && (
        <Card className="p-4 sm:p-5">
          <h3 className="text-[15px] font-semibold text-ink">{t('payouts.history')}</h3>
          <ul className="mt-2 divide-y divide-border/60">
            {(showAll ? data.history : data.history.slice(0, 6)).map((p) => (
              <li key={p.id} className="flex items-center justify-between gap-3 py-2.5">
                <div className="min-w-0">
                  <p className="text-[14px] text-ink">{longDate(p.paidAt, language)}</p>
                  <p className="truncate text-[13px] text-muted">{t('payouts.reference', { reference: p.reference })}</p>
                </div>
                <p className="text-[15px] font-semibold text-ink tabular-nums">{money(p.amount, p.currency, language)}</p>
              </li>
            ))}
          </ul>
          {data.history.length > 6 && (
            <Button variant="ghost" size="sm" className="mt-1 min-h-11" aria-expanded={showAll} onClick={() => setShowAll(!showAll)}>
              {showAll ? t('payouts.showFewer') : t('payouts.showAll', { count: data.history.length })}
            </Button>
          )}
        </Card>
      )}

      <AccountDialog open={editing} onOpenChange={setEditing} current={data} />
    </section>
  )
}

function AccountDialog({ open, onOpenChange, current }: { open: boolean; onOpenChange: (open: boolean) => void; current: ProviderPayouts }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const known = current.account && (payoutBanks as readonly string[]).includes(current.account.bankName)
  const [type, setType] = useState<PayoutAccountType>(current.account?.type ?? 'bank')
  const [bank, setBank] = useState<string>(current.account ? (known ? current.account.bankName : 'other') : 'ABA')
  const [otherBank, setOtherBank] = useState(current.account && !known ? current.account.bankName : '')
  const [name, setName] = useState(current.account?.accountName ?? '')
  const [number, setNumber] = useState('')
  const [khqr, setKhqr] = useState<string | null>(null)
  const owner = khqr ? khqrOwner(khqr) : null
  const read = useMutation({
    mutationFn: async (file: File) => {
      const text = await readQr(file).catch(() => null)
      if (!text) throw new Error(t('payouts.khqrNotFound'))
      if (!khqrOwner(text)) throw new Error(t('payouts.khqrOther'))
      return text
    },
    onSuccess: setKhqr,
  })
  const save = useMutation({
    mutationFn: () => moneyApi.saveAccount(khqr ? { type: 'bank', khqr } : { type, bankName: bank === 'other' ? otherBank.trim() : bank, accountName: name.trim(), accountNumber: number }),
    onSuccess: (data) => {
      queryClient.setQueryData(payoutsKey, data)
      setNumber('')
      setKhqr(null)
      onOpenChange(false)
    },
  })
  const error = save.error instanceof ApiError ? save.error : null

  return (
    <Dialog
      open={open}
      onOpenChange={onOpenChange}
      title={t('payouts.dialogTitle')}
      description={t('payouts.dialogBody')}
      footer={
        <>
          <Button variant="secondary" onClick={() => onOpenChange(false)}>{t('common.cancel')}</Button>
          <Button disabled={save.isPending} onClick={() => save.mutate()}>{save.isPending ? <Spinner /> : t('payouts.save')}</Button>
        </>
      }
    >
      {khqr && owner ? (
        <div className="flex flex-col items-center gap-3 text-center">
          <KhqrCard code={khqr} name={owner.name} label={t('payouts.khqrYours')} />
          <p className="text-[13px] text-muted">{owner.bank}</p>
          <p className="text-[15px] text-ink">{t('payouts.khqrCheck')}</p>
          <Button variant="ghost" size="sm" className="min-h-11" onClick={() => { setKhqr(null); save.reset() }}>{t('payouts.khqrChange')}</Button>
          {error && <p role="alert" className="text-[13px] font-medium text-danger">{error.message}</p>}
        </div>
      ) : (
      <div className="flex flex-col gap-4">
        <div>
          <label className="flex min-h-16 cursor-pointer items-center gap-3 rounded-[var(--radius-field)] bg-primary-tint px-4 py-3 text-primary-dark focus-within:ring-3 focus-within:ring-primary/30">
            {read.isPending ? <Spinner /> : <QrCode aria-hidden className="size-7 shrink-0" />}
            <span>
              <span className="block text-[15px] font-semibold">{t('payouts.khqrUpload')}</span>
              <span className="block text-[13px]">{t('payouts.khqrFast')}</span>
            </span>
            <input type="file" accept="image/*" className="sr-only" aria-label={t('payouts.khqrUpload')} disabled={read.isPending}
              onChange={(e) => {
                const file = e.target.files?.[0]
                e.target.value = '' // the same picture can be chosen again
                if (file) read.mutate(file)
              }} />
          </label>
          {read.error && <p role="alert" className="mt-1.5 text-[13px] font-medium text-danger">{read.error.message}</p>}
          <p className="mt-1.5 text-[13px] text-muted">{t('payouts.khqrHow')}</p>
        </div>
        <p className="flex items-center gap-3 text-[13px] text-muted before:h-px before:flex-1 before:bg-border after:h-px after:flex-1 after:bg-border">{t('payouts.khqrOr')}</p>
        <fieldset className="grid gap-2 sm:grid-cols-2">
          <legend className="mb-1.5 text-[13px] font-medium text-ink">{t('payouts.type')}</legend>
          <ChoiceCard type="radio" name="payout-type" checked={type === 'bank'} onChange={() => setType('bank')} title={t('payouts.bank')} />
          <ChoiceCard type="radio" name="payout-type" checked={type === 'wallet'} onChange={() => setType('wallet')} title={t('payouts.wallet')} />
        </fieldset>
        <label className="flex flex-col gap-1.5">
          <span className="text-[13px] font-medium text-ink">{t('payouts.bankName')}</span>
          <select value={bank} onChange={(e) => setBank(e.target.value)}
            className="min-h-11 rounded-[var(--radius-field)] border border-border bg-surface px-3 text-[15px] text-ink focus-visible:outline-none focus-visible:ring-3 focus-visible:ring-primary/30">
            {payoutBanks.map((b) => <option key={b} value={b}>{b}</option>)}
            <option value="other">{t('payouts.otherBank')}</option>
          </select>
        </label>
        {bank === 'other' && (
          <Field label={t('payouts.otherBankName')} value={otherBank} maxLength={60} onChange={(e) => setOtherBank(e.target.value)}
            error={error?.code === 'payout.bank' ? error.message : undefined} />
        )}
        <Field label={t('payouts.accountName')} hint={t('payouts.accountNameHint')} value={name} maxLength={150} autoComplete="name"
          onChange={(e) => setName(e.target.value)} error={error?.code === 'payout.name' ? error.message : undefined} />
        <Field label={t('payouts.accountNumber')} hint={current.account ? t('payouts.accountNumberHintChange') : t('payouts.accountNumberHint')}
          inputMode="numeric" autoComplete="off" value={number} maxLength={40} onChange={(e) => setNumber(e.target.value)}
          error={error?.code === 'payout.number' ? error.message : undefined} />
        {error && !['payout.bank', 'payout.name', 'payout.number'].includes(error.code ?? '') && (
          <p role="alert" className="text-[13px] font-medium text-danger">{error.message}</p>
        )}
      </div>
      )}
    </Dialog>
  )
}
