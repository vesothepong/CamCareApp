import { BriefcaseBusiness } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { Navigate, useNavigate } from 'react-router'
import { AuthLayout } from '@/components/auth/AuthLayout'
import { Button } from '@/components/ui/button'
import { FullPageSpinner } from '@/components/ui/spinner'
import { hasRole, session, useSession } from '@/lib/session'

/** A signed-in phone number that is not a provider yet. Step 10.3 turns this into the application form. */
export function Join() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const state = useSession()

  if (state.status === 'checking') return <FullPageSpinner label={t('auth.checking')} />
  if (state.status === 'signedOut') return <Navigate to="/sign-in" replace />
  if (hasRole(state.me, 'provider')) return <Navigate to="/provider" replace />

  return (
    <AuthLayout>
      <div className="flex flex-col items-center gap-3 text-center">
        <span className="grid size-14 place-items-center rounded-full bg-primary-tint text-primary">
          <BriefcaseBusiness aria-hidden className="size-7" />
        </span>
        <h1 className="text-[20px] font-semibold text-ink">{t('join.title')}</h1>
        <p className="text-[15px] text-muted">{t('join.body')}</p>
        <Button
          variant="secondary"
          className="mt-2"
          onClick={async () => {
            await session.signOut()
            navigate('/sign-in', { replace: true })
          }}
        >
          {t('join.notYou')}
        </Button>
      </div>
    </AuthLayout>
  )
}
