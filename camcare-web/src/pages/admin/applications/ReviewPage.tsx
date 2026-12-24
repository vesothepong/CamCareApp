import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, CalendarCheck, Check, ChevronRight, ExternalLink, FileText, Mail, Phone, UserRound, X, type LucideIcon } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Dialog } from '@/components/ui/dialog'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { Spinner } from '@/components/ui/spinner'
import { StatusPill, type PillKind } from '@/components/ui/status-pill'
import { TextareaField } from '@/components/ui/textarea'
import { adminApi, adminCategoriesKey, decidedKey, docTypeFallback, pendingKey, type ApplicationReview, type PendingApplication, type ReviewDocument } from '@/lib/admin'
import { ApiError } from '@/lib/api'
import { day, time, type Language } from '@/lib/format'
import { displayPhone } from '@/lib/phone'
import type { DocStatus, ProviderStatus } from '@/lib/provider'
import { cn } from '@/lib/utils'
import { ProviderPhotosPanel } from '../trust/ProviderPhotosPanel'

const statusKind: Record<ProviderStatus, PillKind> = { draft: 'ended', pending: 'waiting', verified: 'done', rejected: 'problem', suspended: 'problem' }
const docKind: Record<DocStatus, PillKind> = { pending: 'waiting', approved: 'done', rejected: 'problem' }
const maxReason = 500

/** /admin/applications/:id: everything needed to approve or reject one application, with the documents side by side. */
export function ReviewPage() {
  const { id = '' } = useParams()
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  // Document links expire after 10 minutes: never reuse an old answer, and reload when the admin comes back to the tab.
  const review = useQuery({ queryKey: ['admin', 'application', id], queryFn: () => adminApi.application(id), staleTime: 0, gcTime: 0, refetchInterval: 8 * 60_000 })
  const categories = useQuery({ queryKey: adminCategoriesKey, queryFn: adminApi.categories })
  const [dialog, setDialog] = useState<'approve' | 'reject' | null>(null)
  const [decided, setDecided] = useState<'verified' | 'rejected' | null>(null)

  const decide = useMutation({
    mutationFn: ({ approve, reason }: { approve: boolean; reason?: string }) => adminApi.decide(id, approve, review.data?.version ?? '', reason),
    onSuccess: async (result) => {
      setDialog(null)
      setDecided(result.status === 'verified' ? 'verified' : 'rejected')
      await Promise.all([queryClient.invalidateQueries({ queryKey: pendingKey }), queryClient.invalidateQueries({ queryKey: decidedKey }), review.refetch()])
    },
    onError: async (e) => {
      if (!(e instanceof ApiError) || !['provider.changed', 'data.concurrent_update'].includes(e.code)) return
      setDialog(null)
      await review.refetch()
    },
  })

  // The version this admin started reading. When the applicant corrects it, say so instead of swapping the details quietly.
  const [reading, setReading] = useState({ id: '', version: '' })
  if (review.data && reading.id !== id) setReading({ id, version: review.data.version })
  const changedWhileReading = review.data?.status === 'pending' && reading.id === id && reading.version !== review.data.version

  if (review.isPending) return <div className="flex flex-col gap-4"><Skeleton className="h-28" /><Skeleton className="h-72" /></div>
  if (review.isError) return <Card><ErrorState message={review.error.message} onRetry={() => void review.refetch()} /></Card>

  const a = review.data
  const current = a.documents.filter((d) => d.current)
  const earlier = a.documents.filter((d) => !d.current)
  const nameOf = (categoryId: string) => {
    const c = categories.data?.find((x) => x.id === categoryId)
    return c ? (language === 'km' && c.nameKm ? c.nameKm : c.nameEn) : '…'
  }
  const next = queryClient.getQueryData<PendingApplication[]>(pendingKey)?.find((p) => p.providerId !== id)
  // Back to the queue while there is work in it; otherwise to the tab where this decided application now is.
  const backTo = a.status === 'pending' || (decided && next) ? '/admin/applications' : `/admin/applications?status=${a.status === 'rejected' ? 'rejected' : 'approved'}`

  return (
    <div className="pb-28 lg:pb-24">
      <Link to={backTo} className="mb-3 inline-flex min-h-11 items-center gap-1.5 text-[15px] font-medium text-primary-dark hover:underline">
        <ArrowLeft aria-hidden className="size-4" />{t('review.back')}
      </Link>
      <div className="mb-5 flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0">
          <h1 className="text-[22px] font-semibold text-ink sm:text-[26px]">{a.businessName}</h1>
          <p className="mt-1 text-[15px] text-muted">
            {t(`apply.${a.type}`)}{a.submittedAt && ` · ${t('review.sent', { day: day(a.submittedAt, language) })}`}
          </p>
          {a.changedAt && <p className="text-[15px] text-muted">{t('review.changedAt', { day: day(a.changedAt, language), time: time(a.changedAt, language) })}</p>}
        </div>
        <StatusPill kind={statusKind[a.status]}>{t(`review.status.${a.status}`)}</StatusPill>
      </div>

      {changedWhileReading && (
        <div role="alert" className="mb-5 flex flex-wrap items-center justify-between gap-3 rounded-[var(--radius-control)] bg-warning-tint px-4 py-3 text-[15px] font-medium text-warning">
          <span>{t('review.changedNotice')}</span>
          <Button size="sm" variant="secondary" className="min-h-11" onClick={() => setReading({ id, version: a.version })}>{t('review.changedOk')}</Button>
        </div>
      )}

      {decided && (
        <div role="status" className="mb-5 flex flex-wrap items-center justify-between gap-3 rounded-[var(--radius-control)] bg-success-tint px-4 py-3 text-[15px] font-medium text-success">
          <span>{t(decided === 'verified' ? 'review.approvedNotice' : 'review.rejectedNotice', { name: a.businessName })}</span>
          {next ? (
            <Button size="sm" className="min-h-11" onClick={() => { setDecided(null); void navigate(`/admin/applications/${next.providerId}`) }}>{t('review.next')}</Button>
          ) : (
            <Button size="sm" variant="secondary" className="min-h-11" onClick={() => void navigate(backTo)}>{t('review.back')}</Button>
          )}
        </div>
      )}

      <div className="grid gap-5 lg:grid-cols-[minmax(0,20rem)_minmax(0,1fr)]">
        {/* On phones the documents come right after who applied and what they offer; the history goes last. */}
        <div className="contents lg:flex lg:flex-col lg:gap-5">
          <Card className="order-1 divide-y divide-border/60 px-5 lg:order-none">
            <section className="py-5">
              <h2 className="text-[14px] font-medium text-muted">{t('review.applicant')}</h2>
              <p className="mt-1 text-[17px] font-semibold text-ink">{a.applicantName}</p>
              {a.phone && (
                <a href={`tel:${a.phone}`} className="mt-1 flex min-h-11 items-center gap-2.5 text-[15px] text-primary-dark hover:underline">
                  <Phone aria-hidden className="size-4 shrink-0" />{displayPhone(a.phone)}
                </a>
              )}
              {a.email && (
                <a href={`mailto:${a.email}`} className="-mb-2.5 flex min-h-11 items-center gap-2.5 break-all text-[15px] text-primary-dark hover:underline">
                  <Mail aria-hidden className="size-4 shrink-0" />{a.email}
                </a>
              )}
            </section>
            <section className="py-5">
              <h2 className="text-[14px] font-medium text-muted">{t('review.offers')}</h2>
              <ul className="mt-2 flex flex-wrap gap-2">
                {a.categoryIds.map((c) => <li key={c} className="rounded-full bg-primary-tint px-3 py-1 text-[14px] font-medium text-primary-dark">{nameOf(c)}</li>)}
              </ul>
            </section>
            {a.bio && (
              <section className="py-5">
                <h2 className="text-[14px] font-medium text-muted">{t('review.about')}</h2>
                <p className="mt-1 whitespace-pre-wrap text-[15px] text-ink">{a.bio}</p>
              </section>
            )}
          </Card>
          {(a.status === 'verified' || a.status === 'suspended') && (
            <Card className="order-3 p-2 lg:order-none">
              <nav aria-label={t('review.moreAbout', { name: a.businessName })}>
                <MoreLink to={`/admin/bookings?q=${encodeURIComponent(a.businessName)}`} icon={CalendarCheck}>{t('review.seeBookings')}</MoreLink>
                <MoreLink to={`/admin/users?q=${encodeURIComponent(a.businessName)}`} icon={UserRound}>{t('review.seeAccount')}</MoreLink>
              </nav>
            </Card>
          )}
          {/* The first submission's date is already under the title: the history starts to matter after a decision. */}
          {a.history.some((h) => h.decidedAt) && <div className="order-4 lg:order-none"><History history={a.history} language={language} /></div>}
        </div>

        <section aria-labelledby="docs-title" className="order-3 lg:order-none lg:col-start-2 lg:row-start-1">
          <h2 id="docs-title" className="mb-1 text-[17px] font-semibold text-ink">{t(a.status === 'pending' ? 'review.toCheck' : 'review.documentsTitle')}</h2>
          <p className="mb-3 text-[14px] text-muted">
            {t(a.documents.length === 0 ? 'review.noDocuments' : a.status === 'pending' ? 'review.toCheckHelp' : 'review.linksHelp')}
          </p>
          <ul className="grid gap-4 sm:grid-cols-2">
            {current.map((d) => <li key={d.id}><DocumentCard doc={d} language={language} /></li>)}
          </ul>
          {earlier.length > 0 && (
            <details className="group mt-5">
              <summary className="flex min-h-11 cursor-pointer items-center text-[15px] font-medium text-primary-dark">{t('review.earlier', { count: earlier.length })}</summary>
              <ul className="mt-3 grid gap-4 sm:grid-cols-2">
                {earlier.map((d) => <li key={d.id}><DocumentCard doc={d} language={language} /></li>)}
              </ul>
            </details>
          )}
          {/* Profile and work photos can only be added after approval. */}
          {(a.status === 'verified' || a.status === 'suspended') && <div className="mt-6"><ProviderPhotosPanel providerId={a.providerId} /></div>}
        </section>
      </div>

      {a.status === 'pending' && (
        <div className="fixed inset-x-0 bottom-[calc(3.5rem+1px+env(safe-area-inset-bottom))] z-20 border-t border-border/70 bg-surface/95 px-4 py-3 backdrop-blur lg:bottom-0 lg:left-64">
          <div className="mx-auto flex max-w-5xl flex-wrap items-center justify-end gap-2">
            <p className="mr-auto hidden text-[14px] text-muted sm:block">{t('review.decideHint')}</p>
            <Button variant="secondary" className="flex-1 border-danger text-danger hover:bg-danger-tint sm:flex-none" disabled={changedWhileReading} onClick={() => setDialog('reject')}>
              <X aria-hidden />{t('review.reject')}
            </Button>
            <Button className="flex-1 sm:flex-none" disabled={changedWhileReading} onClick={() => setDialog('approve')}><Check aria-hidden />{t('review.approve')}</Button>
          </div>
        </div>
      )}

      <Dialog open={dialog === 'approve'} onOpenChange={(o) => !o && setDialog(null)} title={t('review.approveTitle', { name: a.businessName })} description={t('review.approveBody')}
        footer={<>
          <Button variant="ghost" onClick={() => setDialog(null)}>{t('common.cancel')}</Button>
          <Button disabled={decide.isPending} onClick={() => decide.mutate({ approve: true })}>{decide.isPending ? <Spinner /> : <Check aria-hidden />}{t('review.approve')}</Button>
        </>}>
        {decide.error && <p role="alert" className="text-[14px] text-danger">{decide.error.message}</p>}
      </Dialog>

      <RejectDialog open={dialog === 'reject'} name={a.businessName} pending={decide.isPending} error={decide.error?.message ?? null}
        onClose={() => setDialog(null)} onReject={(reason) => decide.mutate({ approve: false, reason })} />
    </div>
  )
}

function MoreLink({ to, icon: Icon, children }: { to: string; icon: LucideIcon; children: React.ReactNode }) {
  return (
    <Link to={to} className="flex min-h-12 items-center gap-3 rounded-[var(--radius-field)] px-3 text-[15px] font-medium text-ink hover:bg-page">
      <Icon aria-hidden className="size-5 text-primary-dark" /><span className="flex-1">{children}</span><ChevronRight aria-hidden className="size-4 text-muted" />
    </Link>
  )
}

function DocumentCard({ doc, language }: { doc: ReviewDocument; language: Language }) {
  const { t } = useTranslation()
  const [broken, setBroken] = useState(false)
  const label = t(`apply.docs.${doc.docType}`, { defaultValue: docTypeFallback(doc.docType) })
  return (
    <Card className="flex h-full flex-col overflow-hidden">
      <a href={doc.url} target="_blank" rel="noopener noreferrer" className="group block bg-neutral-tint" aria-label={t('review.open', { name: label })}>
        {doc.isPdf || broken ? (
          <span className="flex h-56 flex-col items-center justify-center gap-2 text-muted">
            <FileText aria-hidden className="size-10" />
            <span className="text-[14px]">{doc.isPdf ? t('review.pdf') : t('review.noPreview')}</span>
          </span>
        ) : (
          <img src={doc.url} alt="" referrerPolicy="no-referrer" loading="lazy" onError={() => setBroken(true)}
            className="h-56 w-full object-contain p-2 transition-opacity group-hover:opacity-90" />
        )}
      </a>
      <div className="flex flex-1 flex-col border-t border-border/60 p-4">
        <h3 className="text-[15px] font-semibold text-ink">{label}</h3>
        <p className="mt-0.5 text-[13px] text-muted">{t('review.uploaded', { day: day(doc.uploadedAt, language) })}</p>
        <div className="mt-auto flex flex-wrap items-center justify-between gap-x-3 pt-2">
          <a href={doc.url} target="_blank" rel="noopener noreferrer" className="inline-flex min-h-11 items-center gap-1.5 text-[14px] font-medium text-primary-dark hover:underline">
            <ExternalLink aria-hidden className="size-4" />{t('review.openFull')}
          </a>
          <StatusPill kind={docKind[doc.status]}>{t(`review.doc.${doc.status}`)}</StatusPill>
        </div>
      </div>
    </Card>
  )
}

function History({ history, language }: { history: ApplicationReview['history']; language: Language }) {
  const { t } = useTranslation()
  return (
    <Card className="p-5">
      <h2 className="text-[14px] font-medium text-muted">{t('review.history')}</h2>
      <ol className="mt-3 flex flex-col gap-3">
        {history.map((h) => (
          <li key={h.submittedAt} className="border-l-2 border-border pl-3">
            <p className="text-[14px] text-ink">{t('review.sentAt', { day: day(h.submittedAt, language), time: time(h.submittedAt, language) })}</p>
            {h.decidedAt && <p className="text-[14px] font-medium text-ink">{t(`review.decision.${h.status}`, { day: day(h.decidedAt, language) })}</p>}
            {h.note && <p className="mt-0.5 whitespace-pre-line text-[14px] text-muted">{h.note}</p>}
          </li>
        ))}
      </ol>
    </Card>
  )
}

function RejectDialog({ open, name, pending, error, onClose, onReject }: {
  open: boolean; name: string; pending: boolean; error: string | null; onClose: () => void; onReject: (reason: string) => void
}) {
  const { t } = useTranslation()
  const [reason, setReason] = useState('')
  const [tried, setTried] = useState(false)
  const quick = ['blurry', 'missing', 'mismatch'] as const
  const empty = reason.trim().length === 0
  const lines = reason.split('\n').map((l) => l.trim()).filter(Boolean)
  // Each common reason goes on its own line, so the applicant reads a list. Pressing it again takes it out.
  const toggle = (text: string) => setReason((lines.includes(text) ? lines.filter((l) => l !== text) : [...lines, text]).join('\n').slice(0, maxReason))
  return (
    <Dialog open={open} onOpenChange={(o) => { if (!o) { onClose(); setTried(false) } }} title={t('review.rejectTitle', { name })} description={t('review.rejectBody')}
      footer={<>
        <Button variant="ghost" onClick={onClose}>{t('common.cancel')}</Button>
        <Button variant="danger" disabled={pending} onClick={() => { setTried(true); if (!empty) onReject(reason.trim()) }}>
          {pending ? <Spinner /> : <X aria-hidden />}{t('review.reject')}
        </Button>
      </>}>
      <div className="flex flex-col gap-3">
        <div className="flex flex-wrap gap-2" role="group" aria-label={t('review.quickReasons')}>
          {quick.map((q) => {
            const text = t(`review.reasons.${q}`)
            const on = lines.includes(text)
            return (
              <button key={q} type="button" aria-pressed={on} onClick={() => toggle(text)}
                className={cn('inline-flex min-h-11 items-center gap-1.5 rounded-[var(--radius-control)] border px-3.5 py-2 text-left text-[14px] hover:border-primary',
                  on ? 'border-primary bg-primary-tint font-medium text-primary-dark' : 'border-border text-ink')}>
                {on && <Check aria-hidden className="size-4 shrink-0" />}{text}
              </button>
            )
          })}
        </div>
        <TextareaField label={t('review.reason')} hint={t('review.reasonHint')} value={reason} maxLength={maxReason} count rows={4}
          error={tried && empty ? t('review.reasonRequired') : null} onChange={(e) => setReason(e.target.value)} />
        {error && <p role="alert" className="text-[14px] text-danger">{error}</p>}
      </div>
    </Dialog>
  )
}
