import { CircleAlert, Clock, PauseCircle } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { Link, Navigate, useNavigate } from 'react-router'
import { AuthLayout } from '@/components/auth/AuthLayout'
import { Button, buttonVariants } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { ErrorState } from '@/components/ui/states'
import { FullPageSpinner } from '@/components/ui/spinner'
import { StatusPill } from '@/components/ui/status-pill'
import { day, type Language } from '@/lib/format'
import type { MyApplication } from '@/lib/provider'
import { session } from '@/lib/session'
import { useMyApplication } from './useMyApplication'

/**
 * The provider area opens only for verified providers. While the application is pending, rejected or paused,
 * this shows where it stands instead (and checks again by itself every minute while pending).
 */
export function ProviderGate({ children }: { children: React.ReactNode }) {
  const { t } = useTranslation()
  const application = useMyApplication()

  if (application.isPending) return <FullPageSpinner label={t('common.loading')} />
  if (application.isError) {
    return (
      <AuthLayout>
        <ErrorState message={application.error.message} onRetry={() => void application.refetch()} />
      </AuthLayout>
    )
  }

  const data = application.data
  if (!data || data.status === 'draft') return <Navigate to="/join" replace />
  if (data.status === 'verified') return children
  return <StatusScreen application={data} onRefresh={() => void application.refetch()} refreshing={application.isFetching} />
}

function StatusScreen({ application, onRefresh, refreshing }: { application: MyApplication; onRefresh: () => void; refreshing: boolean }) {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const look = {
    pending: { icon: Clock, tone: 'bg-warning-tint text-warning', title: 'application.pendingTitle', body: 'application.pendingBody' },
    rejected: { icon: CircleAlert, tone: 'bg-danger-tint text-danger', title: 'application.rejectedTitle', body: 'application.rejectedBody' },
    suspended: { icon: PauseCircle, tone: 'bg-neutral-tint text-muted', title: 'application.suspendedTitle', body: 'application.suspendedBody' },
  }[application.status as 'pending' | 'rejected' | 'suspended']
  const Icon = look.icon
  const navigate = useNavigate()

  return (
    <AuthLayout
      wide
      footer={
        <Button variant="link" onClick={async () => { await session.signOut(); navigate('/sign-in', { replace: true }) }}>
          {t('common.signOut')}
        </Button>
      }
    >
      <Card className="flex flex-col gap-5 p-6 sm:p-8">
        <div className="flex items-start gap-4">
          <span aria-hidden className={`grid size-12 shrink-0 place-items-center rounded-full ${look.tone}`}>
            <Icon className="size-6" />
          </span>
          <div className="min-w-0">
            <h1 className="text-[22px] font-semibold text-ink">{t(look.title)}</h1>
            <p className="mt-1.5 text-[15px] text-muted">{t(look.body)}</p>
          </div>
        </div>

        {application.status === 'rejected' && application.decisionNote && (
          <blockquote className="rounded-[var(--radius-field)] border-l-4 border-danger bg-danger-tint/60 px-4 py-3 text-[15px] text-ink">
            {application.decisionNote}
          </blockquote>
        )}

        <div className="rounded-[var(--radius-control)] bg-page p-4">
          <div className="flex flex-wrap items-baseline justify-between gap-2">
            <h2 className="text-[15px] font-semibold text-ink">{t('application.whatYouSent')}</h2>
            {application.submittedAt && <span className="text-[13px] text-muted">{t('application.sentOn', { date: day(application.submittedAt, language) })}</span>}
          </div>
          <p className="mt-2 text-[15px] text-ink">{application.businessName}</p>
          <ul className="mt-3 flex flex-col gap-2">
            {application.documents.map((doc) => (
              <li key={doc.docType} className="flex flex-wrap items-center justify-between gap-2">
                <span className="text-[14px] text-ink">{i18n.exists(`apply.docs.${doc.docType}`) ? t(`apply.docs.${doc.docType}`) : doc.docType}</span>
                <StatusPill kind={doc.status === 'approved' ? 'done' : doc.status === 'rejected' ? 'problem' : 'waiting'}>
                  {t(`application.docStatus.${doc.status}`)}
                </StatusPill>
              </li>
            ))}
          </ul>
        </div>

        <div className="flex flex-wrap gap-2">
          {application.status === 'rejected' && (
            <Link to="/join" className={buttonVariants({ className: 'flex-1 sm:flex-none' })}>{t('application.fixAndResend')}</Link>
          )}
          {application.status === 'pending' && (
            <Button variant="secondary" onClick={onRefresh} disabled={refreshing}>{t('application.refresh')}</Button>
          )}
        </div>
      </Card>
    </AuthLayout>
  )
}
