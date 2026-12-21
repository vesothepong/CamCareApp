import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Send } from 'lucide-react'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { StatusPill } from '@/components/ui/status-pill'
import { alertsApi, telegramKey, type TelegramLink } from '@/lib/alerts'
import { shortDay, time, type Language } from '@/lib/format'

/**
 * Telegram alerts: new requests, reminders, payments and messages on the provider's phone, free, through the CamCare bot.
 * Connecting makes a one-time link; opening it in Telegram and pressing Start connects the chat.
 */
export function TelegramCard() {
  const { t, i18n } = useTranslation()
  const language = i18n.language as Language
  const queryClient = useQueryClient()
  const [link, setLink] = useState<TelegramLink | null>(null)
  // While a link is open, check every 3 seconds whether Telegram connected; the link is dropped when it expires.
  const status = useQuery({ queryKey: telegramKey, queryFn: alertsApi.telegram, refetchInterval: (q) => (link && !q.state.data?.linked ? 3000 : false) })
  useEffect(() => {
    if (!link) return
    // setTimeout fires at once past about 24 days, so the wait is capped (a real link lasts 10 minutes).
    const timer = setTimeout(() => setLink(null), Math.min(2_147_483_647, Math.max(0, new Date(link.expiresAt).getTime() - Date.now())))
    return () => clearTimeout(timer)
  }, [link])
  const waiting = link !== null
  const connect = useMutation({ mutationFn: alertsApi.link, onSuccess: setLink })
  const turnOff = useMutation({
    mutationFn: alertsApi.unlink,
    onSuccess: (next) => {
      setLink(null)
      queryClient.setQueryData(telegramKey, next)
    },
  })

  if (status.isPending) return <Skeleton className="h-40" />
  if (status.isError) return <Card><ErrorState message={status.error.message} onRetry={() => void status.refetch()} /></Card>
  const s = status.data
  const linkedNow = s.linked && link !== null

  return (
    <Card className="p-5 sm:p-6">
      <div className="flex flex-wrap items-center gap-2">
        <h2 className="flex-1 text-[17px] font-semibold text-ink">{t('telegram.title')}</h2>
        {s.linked && <StatusPill kind="active">{t('telegram.connected')}</StatusPill>}
      </div>

      {!s.available ? (
        <p className="mt-2 text-[15px] text-muted">{t('telegram.off')}</p>
      ) : s.linked ? (
        <>
          <p className="mt-2 text-[15px] text-ink">{linkedNow ? t('telegram.justConnected') : t('telegram.onBody')}</p>
          {s.linkedAt && <p className="mt-1 text-[13px] text-muted">{t('telegram.since', { time: `${shortDay(s.linkedAt, language)}, ${time(s.linkedAt, language)}` })}</p>}
          <p className="mt-3 text-[13px] text-muted">{t('telegram.privacy')}</p>
          <div className="mt-4">
            <Button variant="secondary" onClick={() => turnOff.mutate()} disabled={turnOff.isPending}>{t('telegram.turnOff')}</Button>
          </div>
        </>
      ) : waiting ? (
        <>
          <ol className="mt-3 flex list-decimal flex-col gap-1.5 pl-5 text-[15px] text-ink">
            <li>{t('telegram.step1')}</li>
            <li>{t('telegram.step2', { bot: `@${s.botUsername}` })}</li>
          </ol>
          <div className="mt-4 flex flex-wrap items-center gap-3">
            <Button asChild>
              <a href={link.url} target="_blank" rel="noopener noreferrer"><Send aria-hidden />{t('telegram.open')}</a>
            </Button>
            <span role="status" className="text-[14px] text-muted">{t('telegram.waiting')}</span>
          </div>
          <p className="mt-3 text-[13px] text-muted">{t('telegram.expires')}</p>
        </>
      ) : (
        <>
          <p className="mt-2 text-[15px] text-ink">{t('telegram.offBody')}</p>
          <p className="mt-1 text-[13px] text-muted">{t('telegram.privacy')}</p>
          {connect.isError && <p role="alert" className="mt-3 text-[14px] text-danger">{connect.error.message}</p>}
          <div className="mt-4">
            <Button onClick={() => connect.mutate()} disabled={connect.isPending}><Send aria-hidden />{t('telegram.connect')}</Button>
          </div>
        </>
      )}
    </Card>
  )
}
