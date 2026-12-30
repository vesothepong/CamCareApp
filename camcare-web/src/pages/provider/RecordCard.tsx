import { useQuery } from '@tanstack/react-query'
import { AlertTriangle } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { Card } from '@/components/ui/card'
import { checksApi, markPoints, recordKey } from '@/lib/checks'
import type { Language } from '@/lib/format'
import { Marks } from '@/pages/admin/checks/ChecksPage'

/** The provider's marks of the last 30 days. Shown only when there is one, or when new customers can't find them. */
export function RecordCard() {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const { data } = useQuery({ queryKey: recordKey, queryFn: checksApi.mine })
  if (!data || (!data.paused && data.marks.length === 0)) return null
  return (
    <Card className={`mb-8 p-5 ${data.paused ? 'border-danger/40' : 'border-warning/40'}`}>
      <h2 className="flex items-center gap-2 text-[17px] font-semibold text-ink">
        <AlertTriangle aria-hidden className={`size-5 ${data.paused ? 'text-danger' : 'text-warning'}`} />
        {data.paused ? t('checks.youPaused') : t('checks.yourMarks', { count: markPoints(data.marks), limit: data.limit })}
      </h2>
      <p className="mt-1 text-[14px] text-ink">{t(data.paused ? 'checks.youPausedBody' : 'checks.yourMarksBody', { limit: data.limit })}</p>
      {data.marks.length > 0 && <Marks own marks={data.marks} language={language} className="mt-3" />}
    </Card>
  )
}
