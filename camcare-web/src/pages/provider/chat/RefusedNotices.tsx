import { useQueryClient } from '@tanstack/react-query'
import { CircleX, X } from 'lucide-react'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useLocation } from 'react-router'
import { alertsKey } from '@/lib/alerts'
import { liveChat, refusedPrice, type ConversationSummary } from '@/lib/chat'
import { useSession } from '@/lib/session'
import { conversationsKey } from './live'

type Notice = { conversationId: string; name: string; price: string }

/**
 * A notice on any provider page, as soon as a customer says no to a price. It stays until the provider closes it or
 * opens that chat, because a notice that leaves by itself is easy to miss. The open chat says it itself.
 */
export function RefusedNotices() {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const state = useSession()
  const myId = state.status === 'signedIn' ? state.me.id : null
  const { pathname } = useLocation()
  const [notices, setNotices] = useState<Notice[]>([])
  const close = (id: string) => setNotices((all) => all.filter((n) => n.conversationId !== id))

  useEffect(() => {
    let bell: ReturnType<typeof setTimeout> | undefined
    const unsubscribe = liveChat.subscribe((event) => {
      if (event.type !== 'message' || event.message.kind !== 'system' || event.message.senderId === myId) return
      const price = refusedPrice(event.message.body)
      if (!price) return
      const conversationId = event.message.conversationId
      const name = queryClient.getQueryData<ConversationSummary[]>(conversationsKey)?.find((c) => c.id === conversationId)?.otherPartyName
        ?? t('chat.refused.customer')
      setNotices((all) => [{ conversationId, name, price }, ...all.filter((n) => n.conversationId !== conversationId)].slice(0, 3))
      // The server writes the alert just after the chat message; without this the bell takes up to a minute.
      clearTimeout(bell)
      bell = setTimeout(() => void queryClient.invalidateQueries({ queryKey: alertsKey }), 2_000)
    })
    return () => {
      unsubscribe()
      clearTimeout(bell)
    }
  }, [myId, queryClient, t])

  const open = /^\/provider\/chat\/([^/]+)/.exec(pathname)?.[1]
  if (open && notices.some((n) => n.conversationId === open)) close(open)

  return (
    <div role="status" className="pointer-events-none fixed inset-x-3 top-18 z-30 flex flex-col gap-2 sm:left-auto sm:right-4 sm:w-88 lg:top-4">
      {notices.map((n) => (
        <div key={n.conversationId} className="pointer-events-auto flex items-start gap-3 rounded-[var(--radius-control)] border border-border bg-surface py-2 pl-4 pr-1 shadow-xl">
          <CircleX aria-hidden className="mt-2.5 size-5 shrink-0 text-danger" />
          <div className="min-w-0 flex-1 pt-2">
            <p className="break-words text-[15px] font-semibold text-ink">{t('chat.refused.title', { name: n.name, price: n.price })}</p>
            <Link to={`/provider/chat/${n.conversationId}`} onClick={() => close(n.conversationId)}
              className="inline-flex min-h-11 items-center text-[14px] font-medium text-primary-dark hover:underline">{t('chat.refused.open')}</Link>
          </div>
          <button type="button" onClick={() => close(n.conversationId)} aria-label={t('common.close')}
            className="grid size-11 shrink-0 place-items-center rounded-full text-muted hover:bg-neutral-tint hover:text-ink">
            <X aria-hidden className="size-5" />
          </button>
        </div>
      ))}
    </div>
  )
}
