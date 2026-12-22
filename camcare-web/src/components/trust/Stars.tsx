import { Star } from 'lucide-react'
import { useTranslation } from 'react-i18next'

/** A 1 to 5 star rating, read out as "4 out of 5 stars". */
export function Stars({ rating }: { rating: number }) {
  const { t } = useTranslation()
  return (
    <span role="img" aria-label={t('providerReviews.stars', { count: rating })} className="inline-flex gap-0.5">
      {[1, 2, 3, 4, 5].map((n) => (
        <Star key={n} aria-hidden className={n <= rating ? 'size-4 fill-warning text-warning' : 'size-4 text-border'} />
      ))}
    </span>
  )
}
