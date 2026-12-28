import { useQueryClient } from '@tanstack/react-query'
import { ArrowLeft } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { Link, Navigate, useNavigate, useSearchParams } from 'react-router'
import { AuthLayout } from '@/components/auth/AuthLayout'
import { SessionCheck } from '@/components/auth/SessionCheck'
import { Button } from '@/components/ui/button'
import { ErrorState } from '@/components/ui/states'
import { FullPageSpinner } from '@/components/ui/spinner'
import { session, useSession } from '@/lib/session'
import { ApplicationForm } from './ApplicationForm'
import { myApplicationKey, useMyApplication } from './useMyApplication'

/**
 * /join: a signed-in phone number applies to become a provider, or fixes a rejected application.
 * With ?change=1 someone whose application is still waiting corrects it. Everyone else whose application is pending,
 * approved or paused goes to the provider area, which shows where it stands.
 */
export function ApplyPage() {
  const { t } = useTranslation()
  const state = useSession()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const application = useMyApplication()
  const [params] = useSearchParams()

  if (state.status === 'checking') return <SessionCheck failed={state.failed} />
  if (state.status === 'signedOut') return <Navigate to="/sign-in" replace />
  if (application.isPending) return <FullPageSpinner label={t('common.loading')} />
  if (application.isError) {
    return (
      <AuthLayout>
        <ErrorState message={application.error.message} onRetry={() => void application.refetch()} />
      </AuthLayout>
    )
  }
  const changing = params.get('change') === '1' && application.data?.status === 'pending'
  if (application.data && !changing && application.data.status !== 'rejected' && application.data.status !== 'draft') return <Navigate to="/provider" replace />

  return (
    <AuthLayout
      wide
      footer={
        <Button variant="link" onClick={async () => { await session.signOut(); navigate('/sign-in', { replace: true }) }}>
          {t('join.notYou')}
        </Button>
      }
    >
      {changing && (
        <Link to="/provider" className="mb-3 inline-flex min-h-11 items-center gap-1.5 px-1 text-[15px] font-medium text-primary-dark hover:underline">
          <ArrowLeft aria-hidden className="size-4" />{t('apply.backToStatus')}
        </Link>
      )}
      <div className="mb-5 px-1">
        <h1 className="text-[24px] font-semibold text-ink">{t(changing ? 'apply.changeTitle' : 'apply.title')}</h1>
        <p className="mt-1.5 text-[15px] text-muted">{t(changing ? 'apply.changeIntro' : 'apply.intro')}</p>
      </div>
      <ApplicationForm
        previous={application.data}
        onDecided={() => { void queryClient.invalidateQueries({ queryKey: myApplicationKey }); navigate('/provider', { replace: true }) }}
        onSent={async () => {
          // Sending the application gives the provider role: load it, then the provider area shows "pending".
          await session.reloadMe()
          await queryClient.invalidateQueries({ queryKey: myApplicationKey })
          navigate('/provider', { replace: true })
        }}
      />
    </AuthLayout>
  )
}
