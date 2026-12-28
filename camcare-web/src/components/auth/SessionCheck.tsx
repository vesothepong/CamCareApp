import { useTranslation } from 'react-i18next'
import { FullPageSpinner } from '@/components/ui/spinner'
import { ErrorState } from '@/components/ui/states'
import type { ApiError } from '@/lib/api'
import { session } from '@/lib/session'

/** While the page looks up who is signed in. When CamCare can't be reached it says so and tries again by itself. */
export function SessionCheck({ failed }: { failed?: ApiError }) {
  const { t } = useTranslation()
  if (!failed) return <FullPageSpinner label={t('auth.checking')} />
  return (
    <main className="grid min-h-dvh place-items-center bg-page">
      <ErrorState message={failed.message} onRetry={() => void session.restore()} />
    </main>
  )
}
