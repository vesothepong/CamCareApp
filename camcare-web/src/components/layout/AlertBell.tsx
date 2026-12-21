import * as Dialog from '@radix-ui/react-dialog'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Bell, BellOff, X } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router'
import { Button } from '@/components/ui/button'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { alertsApi, alertsKey, alertTarget, type Alert } from '@/lib/alerts'
import { shortDay, time, type Language } from '@/lib/format'
import { cn } from '@/lib/utils'

/**
 * The bell: every alert CamCare sent this provider (new requests, payments, messages, reminders), newest first.
 * It checks for new ones every minute; the same alerts also go to Telegram when it is connected.
 */
export function AlertBell({ className }: { className?: string }) {
  const { t, i18n } = useTranslation()
  const language = i18n.language as Language
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const [open, setOpen] = useState(false)
  const alerts = useQuery({ queryKey: alertsKey, queryFn: alertsApi.list, refetchInterval: 60_000 })
  const unread = alerts.data?.unread ?? 0
  const readOne = useMutation({ mutationFn: alertsApi.read, onSuccess: (page) => queryClient.setQueryData(alertsKey, page) })
  const readAll = useMutation({ mutationFn: alertsApi.readAll, onSuccess: (page) => queryClient.setQueryData(alertsKey, page) })

  const openAlert = (alert: Alert) => {
    if (!alert.read) readOne.mutate(alert.id)
    const target = alertTarget(alert)
    setOpen(false)
    if (target) void navigate(target)
  }

  return (
    <Dialog.Root open={open} onOpenChange={(next) => { setOpen(next); if (next) void alerts.refetch() }}>
      <Dialog.Trigger
        className={cn('relative grid size-11 place-items-center rounded-full text-ink hover:bg-neutral-tint', className)}
        aria-label={unread ? t('alerts.openUnread', { count: unread }) : t('alerts.open')}
      >
        <Bell aria-hidden className="size-[22px]" />
        {unread > 0 && (
          <span aria-hidden className="absolute right-1 top-1 grid h-[18px] min-w-[18px] place-items-center rounded-full bg-danger px-1 text-[11px] font-semibold leading-none text-white ring-2 ring-surface">
            {unread > 99 ? '99+' : unread}
          </span>
        )}
      </Dialog.Trigger>
      <Dialog.Portal>
        <Dialog.Overlay className="fixed inset-0 z-40 bg-ink/40" />
        <Dialog.Content className="fixed inset-y-0 right-0 z-50 flex w-[min(26rem,92vw)] flex-col bg-surface shadow-xl focus:outline-none">
          <div className="flex items-center gap-2 border-b border-border/70 px-4 py-3">
            <Dialog.Title className="flex-1 text-[17px] font-semibold text-ink">{t('alerts.title')}</Dialog.Title>
            {unread > 0 && (
              <Button variant="link" size="sm" onClick={() => readAll.mutate()} disabled={readAll.isPending}>{t('alerts.readAll')}</Button>
            )}
            <Dialog.Close className="grid size-11 place-items-center rounded-full hover:bg-neutral-tint" aria-label={t('common.close')}>
              <X aria-hidden className="size-5" />
            </Dialog.Close>
          </div>
          <Dialog.Description className="sr-only">{t('alerts.description')}</Dialog.Description>
          <div className="flex-1 overflow-y-auto">
            {alerts.isPending ? (
              <div className="flex flex-col gap-3 p-4"><Skeleton className="h-16" /><Skeleton className="h-16" /><Skeleton className="h-16" /></div>
            ) : alerts.isError ? (
              <div className="p-4"><ErrorState message={alerts.error.message} onRetry={() => void alerts.refetch()} /></div>
            ) : alerts.data.items.length === 0 ? (
              <div className="flex flex-col items-center gap-2 px-6 py-14 text-center">
                <BellOff aria-hidden className="size-8 text-muted" />
                <p className="text-[15px] font-medium text-ink">{t('alerts.emptyTitle')}</p>
                <p className="text-[14px] text-muted">{t('alerts.emptyBody')}</p>
              </div>
            ) : (
              <ul className="divide-y divide-border/70">
                {alerts.data.items.map((alert) => (
                  <li key={alert.id}>
                    <button
                      type="button"
                      onClick={() => openAlert(alert)}
                      className={cn('flex w-full gap-3 px-4 py-3.5 text-left hover:bg-neutral-tint focus-visible:bg-neutral-tint focus-visible:outline-none', !alert.read && 'bg-primary-tint/40')}
                    >
                      <span aria-hidden className={cn('mt-1.5 size-2 shrink-0 rounded-full', alert.read ? 'bg-transparent' : 'bg-primary')} />
                      <span className="min-w-0 flex-1">
                        <span className={cn('block text-[15px] text-ink', !alert.read && 'font-semibold')}>{alert.title}</span>
                        {alert.body && <span className="mt-0.5 line-clamp-2 block text-[14px] text-muted">{alert.body}</span>}
                        <span className="mt-1 block text-[12px] text-muted">
                          {shortDay(alert.createdAt, language)}, {time(alert.createdAt, language)}
                          {!alert.read && <span className="sr-only">, {t('alerts.unread')}</span>}
                        </span>
                      </span>
                    </button>
                  </li>
                ))}
              </ul>
            )}
          </div>
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  )
}
