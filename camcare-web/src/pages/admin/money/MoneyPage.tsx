import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Banknote, CheckCircle2, Download, FlaskConical, Landmark, Mail, Phone, ShieldAlert, Undo2 } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { PageHeader } from '@/components/layout/PageHeader'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { ChoiceCard } from '@/components/ui/choice'
import { Field } from '@/components/ui/field'
import { ProofPhoto } from '@/components/ui/proof-photo'
import { KhqrCard } from '@/components/ui/khqr-card'
import { Spinner } from '@/components/ui/spinner'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { TextareaField } from '@/components/ui/textarea'
import { ApiError } from '@/lib/api'
import { day, money, shortDay, type Language } from '@/lib/format'
import { moneyApi, type AdminDispute, type AdminMoney, type AdminRefund, type DisputeDecision, type Payee, type ProblemFault } from '@/lib/money'
import { displayPhone } from '@/lib/phone'

export const adminMoneyKey = ['admin', 'money'] as const

/**
 * /admin/money: everything that needs the admin's hand with real money. Refunds to send back to customers, problems
 * customers reported, and the weekly payouts to providers. Each one is done by sending the money from CamCare's bank
 * or app first, then recording the transfer reference here.
 */
export function AdminMoneyPage() {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const queue = useQuery({ queryKey: adminMoneyKey, queryFn: moneyApi.admin, refetchInterval: 60_000 })

  return (
    <div className="mx-auto max-w-4xl">
      <PageHeader title={t('adminMoney.title')} description={t('adminMoney.description')}
        actions={<Button asChild variant="secondary"><Link to="/admin/exports"><Download aria-hidden />{t('adminMoney.exports')}</Link></Button>} />
      {queue.isPending ? (
        <div className="flex flex-col gap-3">{[0, 1, 2].map((i) => <Skeleton key={i} className="h-40" />)}</div>
      ) : queue.isError ? (
        <Card><ErrorState message={queue.error.message} onRetry={() => void queue.refetch()} /></Card>
      ) : (
        <div className="flex flex-col gap-8">
          <Section icon={Undo2} title={t('adminMoney.refunds', { count: queue.data.refunds.length })} empty={t('adminMoney.noRefunds')} help={t('adminMoney.refundsHelp')}>
            {queue.data.refunds.map((r) => <RefundCard key={r.id} refund={r} language={language} />)}
          </Section>
          <Section icon={ShieldAlert} title={t('adminMoney.disputes', { count: queue.data.disputes.length })} empty={t('adminMoney.noDisputes')} help={t('adminMoney.disputesHelp')}>
            {queue.data.disputes.map((d) => d.kind ? <FaultCard key={d.id} dispute={d} language={language} /> : <DisputeCard key={d.id} dispute={d} language={language} />)}
          </Section>
          <Section icon={Banknote} title={t('adminMoney.payouts', { count: queue.data.payouts.length })} empty={t('adminMoney.noPayouts')} help={t('adminMoney.payoutsHelp')}>
            {queue.data.payouts.map((p) => <PayeeCard key={p.providerId} payee={p} language={language} />)}
          </Section>
        </div>
      )}
    </div>
  )
}

function Section({ icon: Icon, title, empty, help, children }: { icon: React.ComponentType<{ className?: string }>; title: string; empty: string; help: string; children: React.ReactNode[] }) {
  return (
    <section aria-label={title} className="flex flex-col gap-3">
      <div>
        <h2 className="flex items-center gap-2 text-[18px] font-semibold text-ink"><Icon aria-hidden className="size-5 text-primary" />{title}</h2>
        <p className="text-[14px] text-muted">{help}</p>
      </div>
      {children.length === 0 ? (
        <Card className="flex items-center gap-3 p-4 text-[15px] text-muted"><CheckCircle2 aria-hidden className="size-5 text-success" />{empty}</Card>
      ) : children}
    </section>
  )
}

/** After any action the whole queue comes back, so the list updates in one step. */
function useQueueAction<T>(run: (input: T) => Promise<AdminMoney>) {
  const queryClient = useQueryClient()
  return useMutation({ mutationFn: run, onSuccess: (data) => queryClient.setQueryData(adminMoneyKey, data) })
}

function errorFor(error: unknown, codes: string[]) {
  return error instanceof ApiError && codes.includes(error.code) ? error.message : null
}

function OtherError({ error, codes }: { error: unknown; codes: string[] }) {
  return error instanceof ApiError && !codes.includes(error.code) ? <p role="alert" className="text-[13px] font-medium text-danger">{error.message}</p> : null
}

/** The full account to send money to. */
function SendTo({ bank, name, number }: { bank: string; name: string; number: string }) {
  const { t } = useTranslation()
  return (
    <div className="mt-3 flex items-start gap-3 rounded-[var(--radius-field)] bg-page px-3.5 py-3">
      <Landmark aria-hidden className="mt-0.5 size-5 shrink-0 text-primary" />
      <dl className="grid gap-x-6 gap-y-1 text-[14px] sm:grid-cols-3">
        <div><dt className="text-muted">{t('adminMoney.sendTo')}</dt><dd className="font-medium text-ink">{bank}</dd></div>
        <div><dt className="text-muted">{t('payouts.accountName')}</dt><dd className="font-medium text-ink">{name}</dd></div>
        <div><dt className="text-muted">{t('payouts.accountNumber')}</dt><dd className="font-mono font-medium break-all text-ink">{number}</dd></div>
      </dl>
    </div>
  )
}

/**
 * The KHQR to scan, with the amount already inside. If a bank app doesn't accept it, the person's own code is one
 * click away; then the amount is typed.
 */
function ScanToPay({ code, plain, name, amount, currency, language }: {
  code: string | null; plain: string | null; name: string; amount: number; currency: string; language: Language
}) {
  const { t } = useTranslation()
  const [usePlain, setUsePlain] = useState(false)
  if (!code) return null
  const withoutAmount = usePlain && plain !== null
  const total = money(amount, currency, language)
  return (
    <div className="mt-4 flex flex-wrap items-center gap-x-8 gap-y-4">
      <KhqrCard code={withoutAmount ? plain : code} name={name} label={t('adminMoney.khqrOf', { name })}
        {...(withoutAmount ? {} : { amount, currency })} />
      <div className="min-w-48 flex-1">
        <ol className="list-decimal space-y-1.5 pl-5 text-[14px] text-ink">
          <li>{t('adminMoney.khqrScan')}</li>
          <li>{t('adminMoney.khqrName', { name })}</li>
          <li>{t(withoutAmount ? 'adminMoney.khqrAmount' : 'adminMoney.khqrAmountInside', { amount: total })}</li>
        </ol>
        {plain && (
          <Button variant="ghost" size="sm" className="mt-2 min-h-11" onClick={() => setUsePlain(!usePlain)}>
            {t(withoutAmount ? 'adminMoney.khqrWithAmount' : 'adminMoney.khqrPlain')}
          </Button>
        )}
      </div>
    </div>
  )
}

/** Payments made with the development simulator carry this reference: no money ever arrived for them. */
const isTestPayment = (reference: string | null) => reference?.startsWith('sim-') ?? false

function RefundCard({ refund, language }: { refund: AdminRefund; language: Language }) {
  const { t } = useTranslation()
  const [reference, setReference] = useState('')
  // Without an account the money has probably not been sent, and marking it sent tells the customer that it was.
  const [sentAnotherWay, setSentAnotherWay] = useState(false)
  const send = useQueueAction(() => moneyApi.markRefundSent(refund.id, reference.trim()))
  return (
    <Card className="p-4 sm:p-5">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0">
          <p className="text-[22px] font-semibold text-ink tabular-nums">{money(refund.amount, refund.currency, language)}</p>
          <p className="text-[15px] font-medium text-ink">{refund.customerName}</p>
          <div className="flex flex-wrap gap-x-5">
            {refund.customerPhone && (
              <a href={`tel:${refund.customerPhone}`} className="inline-flex min-h-11 items-center gap-2 text-[14px] text-primary-dark hover:underline">
                <Phone aria-hidden className="size-4 shrink-0" />{displayPhone(refund.customerPhone)}
              </a>
            )}
            {refund.customerEmail && (
              <a href={`mailto:${refund.customerEmail}`} className="inline-flex min-h-11 items-center gap-2 text-[14px] break-all text-primary-dark hover:underline">
                <Mail aria-hidden className="size-4 shrink-0" />{refund.customerEmail}
              </a>
            )}
          </div>
        </div>
        <div className="sm:text-right text-[13px] text-muted">
          <Link to={`/admin/bookings?q=${refund.bookingCode}`} className="font-medium text-primary-dark hover:underline">{refund.bookingCode}</Link>
          <p>{t('adminMoney.owedSince', { day: shortDay(refund.createdAt, language) })}</p>
          {refund.paymentReference && <p>{t('adminMoney.paidWith', { reference: refund.paymentReference })}</p>}
        </div>
      </div>
      {refund.reason && <p className="mt-1 text-[14px] text-ink">{refund.reason}</p>}
      {isTestPayment(refund.paymentReference) && (
        <p className="mt-3 flex items-start gap-2.5 rounded-[var(--radius-field)] bg-primary-tint px-3.5 py-3 text-[14px] font-medium text-primary-dark">
          <FlaskConical aria-hidden className="mt-0.5 size-4 shrink-0" />{t('adminMoney.testPayment')}
        </p>
      )}
      {refund.account ? (
        <>
          <SendTo bank={refund.account.bankName} name={refund.account.accountName} number={refund.account.accountNumber} />
          <ScanToPay code={refund.payKhqr} plain={refund.account.khqr} name={refund.account.accountName} amount={refund.amount} currency={refund.currency} language={language} />
        </>
      ) : (
        <p className="mt-3 rounded-[var(--radius-field)] bg-warning-tint px-3.5 py-3 text-[14px] font-medium text-warning">{t('adminMoney.noRefundAccount')}</p>
      )}
      {!refund.account && !sentAnotherWay ? (
        <Button variant="secondary" size="sm" className="mt-3 min-h-11" onClick={() => setSentAnotherWay(true)}>{t('adminMoney.sentAnotherWay')}</Button>
      ) : <div className="mt-3 flex flex-col gap-2 border-t border-border/70 pt-3 sm:flex-row sm:items-start">
        <Field className="flex-1" label={t('adminMoney.refundReference')} hint={t('adminMoney.referenceHint')} value={reference} maxLength={100}
          onChange={(e) => setReference(e.target.value)} error={errorFor(send.error, ['refund.reference'])} />
        <Button disabled={send.isPending} onClick={() => send.mutate(undefined)} className="sm:mt-[1.6rem]">
          {send.isPending ? <Spinner /> : t('adminMoney.markSent')}
        </Button>
      </div>}
      <OtherError error={send.error} codes={['refund.reference']} />
    </Card>
  )
}

function DisputeHead({ dispute, language }: { dispute: AdminDispute; language: Language }) {
  const { t } = useTranslation()
  return (
    <div className="flex flex-wrap items-start justify-between gap-3">
      <div className="min-w-0">
        <p className="text-[16px] font-semibold text-ink">{dispute.serviceTitle}</p>
        <p className="text-[14px] text-muted">{t('adminMoney.between', { customer: dispute.customerName, provider: dispute.providerName })}</p>
        {!!dispute.recentMarks && <p className="mt-1 text-[14px] font-medium text-warning">{t('adminMoney.marks', { count: dispute.recentMarks })}</p>}
      </div>
      <div className="text-right text-[13px] text-muted">
        <Link to={`/admin/bookings?q=${dispute.bookingCode}`} className="font-medium text-primary-dark hover:underline">{dispute.bookingCode}</Link>
        <p className="text-[15px] font-semibold text-ink tabular-nums">{money(dispute.total, dispute.currency, language)}</p>
        <p>{t('adminMoney.reportedOn', { day: day(dispute.createdAt, language) })}</p>
      </div>
    </div>
  )
}

function Side({ title, text, missing, photo, photoLabel }: { title: string; text: string | null; missing: string; photo?: string | null; photoLabel?: string }) {
  return (
    <div className="rounded-[var(--radius-field)] bg-page px-3.5 py-3">
      <h3 className="text-[13px] font-medium text-muted">{title}</h3>
      <p className={text ? 'text-[15px] break-words text-ink' : 'text-[15px] italic text-muted'}>{text ?? missing}</p>
      {photo && <ProofPhoto url={photo} label={photoLabel ?? title} />}
    </div>
  )
}

const faults: ProblemFault[] = ['provider', 'nobody', 'customer']
/** After "nobody came" the job may also have been done: then the provider is paid and it is nobody's fault. */
const cameChoices: (ProblemFault | 'release')[] = ['provider', 'release', 'customer', 'nobody']

/** A problem where the two sides don't agree, or the customer didn't answer: whose fault is it? */
function FaultCard({ dispute, language }: { dispute: AdminDispute; language: Language }) {
  const { t } = useTranslation()
  const [fault, setFault] = useState<ProblemFault | 'release' | null>(null)
  const [note, setNote] = useState('')
  const decide = useQueueAction(() => fault === 'release'
    ? moneyApi.decide(dispute.id, 'release', null, note.trim() || null, false)
    : moneyApi.decideFault(dispute.id, fault!, note.trim() || null))
  const nobodyCame = dispute.kind === 'nobody_came'
  const amount = (n: number) => money(n, dispute.currency, language)
  const keeps = dispute.providerKeeps ?? 0
  const amounts = { total: amount(dispute.total), keeps: amount(keeps), refund: amount(dispute.total - keeps) }

  return (
    <Card className="p-4 sm:p-5">
      <DisputeHead dispute={dispute} language={language} />
      <p className="mt-3 text-[15px] font-medium text-ink">{t(`adminMoney.reported.${dispute.kind!}`)}</p>
      <div className="mt-2 grid gap-3 sm:grid-cols-2">
        <Side title={t('adminMoney.providerSays')} text={nobodyCame ? dispute.providerResponse : dispute.reason} missing={t('adminMoney.noAnswerYet')} photo={dispute.providerPhotoUrl} photoLabel={t('adminMoney.providerPhoto')} />
        <Side title={t('adminMoney.customerSays')} text={nobodyCame ? t('adminMoney.nobodyCame') : dispute.customerResponse ?? null} missing={t('adminMoney.noAnswerInTime')} photo={dispute.customerPhotoUrl} photoLabel={t('adminMoney.customerPhoto')} />
      </div>
      <fieldset className={`mt-4 grid gap-2 border-t border-border/70 pt-4 ${nobodyCame ? 'sm:grid-cols-2' : 'sm:grid-cols-3'}`}>
        <legend className="mb-1.5 text-[13px] font-medium text-ink">{t(nobodyCame ? 'adminMoney.whatHappened' : 'adminMoney.whoseFault')}</legend>
        {(nobodyCame ? cameChoices : faults).map((f) => (
          <ChoiceCard key={f} type="radio" name={`fault-${dispute.id}`} checked={fault === f} onChange={() => setFault(f)}
            title={t(`adminMoney.${nobodyCame ? 'came' : 'fault'}.${f}`)} description={t(`adminMoney.${nobodyCame ? 'cameHelp' : 'faultHelp'}.${f}`, amounts)} />
        ))}
      </fieldset>
      <div className="mt-3 flex flex-col gap-3">
        <TextareaField label={t('adminMoney.note')} hint={t('adminMoney.noteHint')} value={note} maxLength={1000} onChange={(e) => setNote(e.target.value)}
          error={errorFor(decide.error, ['dispute.note'])} />
        <div>
          <Button disabled={decide.isPending || !fault} onClick={() => decide.mutate(undefined)}>{decide.isPending ? <Spinner /> : t('adminMoney.decide')}</Button>
        </div>
        <OtherError error={decide.error} codes={['dispute.note']} />
      </div>
    </Card>
  )
}

function DisputeCard({ dispute, language }: { dispute: AdminDispute; language: Language }) {
  const { t } = useTranslation()
  const [decision, setDecision] = useState<DisputeDecision>('refund')
  const [amount, setAmount] = useState('')
  const [note, setNote] = useState('')
  // A full refund is nearly always the provider's fault (nobody came, the work was bad), so the mark is ticked for it.
  // Not when nobody said anything: then the admin has to find out first.
  const [chosenMark, setChosenMark] = useState<boolean | null>(null)
  const mark = decision !== 'release' && (chosenMark ?? (decision === 'refund' && !dispute.automatic))
  const decide = useQueueAction(() =>
    moneyApi.decide(dispute.id, decision, decision === 'partial_refund' ? Number(amount) : null, note.trim() || null, mark))
  const total = money(dispute.total, dispute.currency, language)

  return (
    <Card className="p-4 sm:p-5">
      <DisputeHead dispute={dispute} language={language} />
      {dispute.automatic && <p className="mt-3 text-[15px] font-medium text-ink">{t('adminMoney.automatic')}</p>}
      <div className="mt-3 grid gap-3 sm:grid-cols-2">
        <Side title={t('adminMoney.customerSays')} text={dispute.automatic ? null : dispute.reason} missing={t('adminMoney.neverAnswered')} />
        <Side title={t('adminMoney.providerSays')} text={dispute.providerResponse} missing={t('adminMoney.noAnswerYet')} />
      </div>
      <fieldset className="mt-4 grid gap-2 border-t border-border/70 pt-4 sm:grid-cols-3">
        <legend className="mb-1.5 text-[13px] font-medium text-ink">{t('adminMoney.decision')}</legend>
        <ChoiceCard type="radio" name={`decision-${dispute.id}`} checked={decision === 'refund'} onChange={() => setDecision('refund')}
          title={t('adminMoney.fullRefund')} description={t('adminMoney.fullRefundHelp', { total })} />
        <ChoiceCard type="radio" name={`decision-${dispute.id}`} checked={decision === 'partial_refund'} onChange={() => setDecision('partial_refund')}
          title={t('adminMoney.partRefund')} description={t('adminMoney.partRefundHelp')} />
        <ChoiceCard type="radio" name={`decision-${dispute.id}`} checked={decision === 'release'} onChange={() => setDecision('release')}
          title={t('adminMoney.release')} description={t('adminMoney.releaseHelp')} />
      </fieldset>
      <div className="mt-3 flex flex-col gap-3">
        {decision === 'partial_refund' && (
          <Field label={t('adminMoney.refundAmount', { currency: dispute.currency })} inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)}
            error={errorFor(decide.error, ['dispute.refund_amount'])} />
        )}
        {decision !== 'release' && (
          <ChoiceCard type="checkbox" name={`mark-${dispute.id}`} checked={mark} onChange={setChosenMark} title={t('adminMoney.mark')} description={t('adminMoney.markHelp')} />
        )}
        <TextareaField label={t('adminMoney.note')} hint={t('adminMoney.noteHint')} value={note} maxLength={1000} onChange={(e) => setNote(e.target.value)}
          error={errorFor(decide.error, ['dispute.note'])} />
        <div>
          <Button variant={decision === 'release' ? 'primary' : 'danger'} disabled={decide.isPending} onClick={() => decide.mutate(undefined)}>
            {decide.isPending ? <Spinner /> : t(`adminMoney.confirm.${decision}`)}
          </Button>
        </div>
        <OtherError error={decide.error} codes={['dispute.refund_amount', 'dispute.note']} />
      </div>
    </Card>
  )
}

function PayeeCard({ payee, language }: { payee: Payee; language: Language }) {
  const { t } = useTranslation()
  const owed = payee.balances.filter((b) => b.available > 0)
  const first = owed[0]
  const [amount, setAmount] = useState(first ? first.available.toFixed(2) : '')
  const [reference, setReference] = useState('')
  const pay = useQueueAction(() => moneyApi.pay(payee.providerId, Number(amount), first?.currency ?? 'USD', reference.trim()))

  return (
    <Card className="p-4 sm:p-5">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0">
          <p className="text-[16px] font-semibold text-ink">{payee.businessName}</p>
          {payee.phone && <p className="text-[14px] text-muted">{displayPhone(payee.phone)}</p>}
          <p className="text-[13px] text-muted">{payee.lastPaidAt ? t('adminMoney.lastPaid', { day: shortDay(payee.lastPaidAt, language) }) : t('adminMoney.neverPaid')}</p>
        </div>
        <div className="text-right">
          <p className="text-[13px] text-muted">{t('adminMoney.owed')}</p>
          {owed.map((b) => <p key={b.currency} className="text-[22px] font-semibold text-ink tabular-nums">{money(b.available, b.currency, language)}</p>)}
        </div>
      </div>
      {payee.account ? (
        <>
          <SendTo bank={`${payee.account.bankName} (${t(`payouts.${payee.account.type}`)})`} name={payee.account.accountName} number={payee.account.accountNumber} />
          {first && Number(amount) === first.available ? (
            <ScanToPay code={payee.payKhqr} plain={payee.account.khqr} name={payee.account.accountName} amount={first.available} currency={first.currency} language={language} />
          ) : payee.payKhqr && first && (
            <p className="mt-3 text-[14px] text-muted">{t('adminMoney.khqrFullOnly', { amount: money(first.available, first.currency, language) })}</p>
          )}
        </>
      ) : (
        <p className="mt-3 rounded-[var(--radius-field)] bg-warning-tint px-3.5 py-3 text-[14px] font-medium text-warning">{t('adminMoney.noAccount')}</p>
      )}
      {payee.account && first && (
        <div className="mt-3 flex flex-col gap-2 border-t border-border/70 pt-3 sm:flex-row sm:items-start">
          <Field className="sm:w-36" label={t('adminMoney.amount', { currency: first.currency })} inputMode="decimal" value={amount}
            onChange={(e) => setAmount(e.target.value)} error={errorFor(pay.error, ['payout.amount'])} />
          <Field className="flex-1" label={t('adminMoney.payoutReference')} hint={t('adminMoney.referenceHint')} value={reference} maxLength={100}
            onChange={(e) => setReference(e.target.value)} error={errorFor(pay.error, ['payout.reference'])} />
          <Button disabled={pay.isPending} onClick={() => pay.mutate(undefined)} className="sm:mt-[1.6rem]">
            {pay.isPending ? <Spinner /> : t('adminMoney.recordPayout')}
          </Button>
        </div>
      )}
      <OtherError error={pay.error} codes={['payout.amount', 'payout.reference']} />
    </Card>
  )
}
