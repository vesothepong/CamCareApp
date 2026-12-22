import { useQuery } from '@tanstack/react-query'
import { LifeBuoy, Mail, Send } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Skeleton } from '@/components/ui/states'
import { accountApi, supportKey } from '@/lib/account'
import { LegalLinks } from '@/pages/legal/LegalPage'

/** Help and support: CamCare's Telegram and email (set on the server), the hours, and the policies. */
export function HelpCard() {
  const { t } = useTranslation()
  const support = useQuery({ queryKey: supportKey, queryFn: accountApi.support, staleTime: 10 * 60_000 })
  const s = support.data

  return (
    <Card className="p-5 sm:p-6">
      <h2 className="flex items-center gap-2 text-[17px] font-semibold text-ink"><LifeBuoy aria-hidden className="size-5 text-primary" />{t('help.title')}</h2>
      {support.isPending ? (
        <Skeleton className="mt-3 h-16" />
      ) : s?.available ? (
        <>
          <p className="mt-2 text-[15px] text-ink">{t('help.body')}</p>
          {s.hours && <p className="mt-1 text-[14px] text-muted">{t('help.hoursLine', { hours: s.hours })}</p>}
          <div className="mt-4 flex flex-col gap-3 sm:flex-row sm:flex-wrap">
            {s.telegramUrl && (
              <Button asChild className="whitespace-normal py-2 text-center">
                <a href={s.telegramUrl} target="_blank" rel="noopener noreferrer"><Send aria-hidden />{t('help.openTelegram', { name: `@${s.telegram}` })}</a>
              </Button>
            )}
            {s.email && (
              <Button asChild variant="secondary" className="break-all">
                <a href={`mailto:${s.email}`}><Mail aria-hidden />{s.email}</a>
              </Button>
            )}
          </div>
        </>
      ) : (
        <p className="mt-2 text-[15px] text-muted">{t('help.unavailable')}</p>
      )}
      <LegalLinks className="mt-3 flex gap-5 text-[14px]" />
    </Card>
  )
}
