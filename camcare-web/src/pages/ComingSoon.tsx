import { Hammer } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { PageHeader } from '@/components/layout/PageHeader'
import { Card } from '@/components/ui/card'
import { EmptyState } from '@/components/ui/states'

/** A page from the plan that a later step of Phase 10 builds. */
export function ComingSoon({ titleKey, step }: { titleKey: string; step: string }) {
  const { t } = useTranslation()
  return (
    <>
      <PageHeader title={t(titleKey)} />
      <Card>
        <EmptyState icon={Hammer} title={t('common.comingSoon', { step })} body={t('common.comingSoonBody', { step })} />
      </Card>
    </>
  )
}
