import { Compass } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { buttonVariants } from '@/components/ui/button'
import { EmptyState } from '@/components/ui/states'

export function NotFound() {
  const { t } = useTranslation()
  return (
    <div className="grid min-h-dvh place-items-center bg-page p-6">
      <EmptyState icon={Compass} title={t('common.notFound')} body={t('common.notFoundBody')}>
        <Link to="/" className={buttonVariants({ variant: 'secondary', className: 'mt-3' })}>
          {t('common.goHome')}
        </Link>
      </EmptyState>
    </div>
  )
}
