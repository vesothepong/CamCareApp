import { useTranslation } from 'react-i18next'
import type { ReviewReason } from '@/lib/trust'

/** What the customer tapped for a low rating. "Something else" is not shown: their own words say it. */
export function ReviewReasons({ reasons }: { reasons?: ReviewReason[] }) {
  const { t } = useTranslation()
  const shown = (reasons ?? []).filter((r) => r !== 'other')
  if (shown.length === 0) return null
  return (
    <ul aria-label={t('providerReviews.wentWrong')} className="mt-2 flex flex-wrap gap-1.5">
      {shown.map((r) => <li key={r} className="rounded-full bg-warning-tint px-2.5 py-1 text-[13px] font-medium text-warning">{t(`providerReviews.reason.${r}`)}</li>)}
    </ul>
  )
}
