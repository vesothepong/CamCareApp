import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useSyncExternalStore } from 'react'
import { useTranslation } from 'react-i18next'
import { chatApi, liveChat, previewOf, type ConversationSummary } from '@/lib/chat'
import { useSession } from '@/lib/session'

export const conversationsKey = ['conversations'] as const

/** The chat on screen right now: its new messages are read straight away, so they do not count as unread. */
let openConversation: string | null = null
export const setOpenConversation = (id: string | null) => { openConversation = id }

export function useConversations(enabled = true) {
  return useQuery({ queryKey: conversationsKey, queryFn: chatApi.list, enabled, refetchInterval: 60_000 })
}

export function useUnreadChats(enabled: boolean) {
  const conversations = useConversations(enabled)
  return (conversations.data ?? []).reduce((sum, c) => sum + c.unread, 0)
}

export function useLive() {
  return useSyncExternalStore(liveChat.onStateChange, liveChat.isLive)
}

/**
 * Keeps the live connection open while the provider area is on screen, and keeps the chat list (and the unread
 * badge) up to date from it. Open chat pages listen for their own messages too.
 */
export function useChatLiveBridge() {
  const queryClient = useQueryClient()
  const state = useSession()
  const { t } = useTranslation()
  const myId = state.status === 'signedIn' ? state.me.id : null

  useEffect(() => {
    if (!myId) return
    void liveChat.start()
    const unsubscribe = liveChat.subscribe((event) => {
      if (event.type === 'reconnected') {
        void queryClient.invalidateQueries({ queryKey: conversationsKey })
        return
      }
      if (event.type !== 'message') return
      const m = event.message
      const list = queryClient.getQueryData<ConversationSummary[]>(conversationsKey)
      const known = list?.find((c) => c.id === m.conversationId)
      if (!list || !known) {
        void queryClient.invalidateQueries({ queryKey: conversationsKey })
        return
      }
      // A new request is the booking this chat is about now, so the header must not open the old one.
      if (m.kind !== 'text') void queryClient.invalidateQueries({ queryKey: conversationsKey })
      const updated: ConversationSummary = {
        ...known,
        ...(m.request && { bookingId: m.request.bookingId, bookingCode: m.request.bookingCode }),
        lastMessage: previewOf(m, { photo: t('chat.photo'), quotation: t('chat.quotation') }),
        lastMessageAt: m.sentAt,
        unread: m.senderId !== myId && openConversation !== m.conversationId ? known.unread + 1 : known.unread,
      }
      queryClient.setQueryData<ConversationSummary[]>(conversationsKey, [updated, ...list.filter((c) => c.id !== m.conversationId)])
    })
    return () => {
      unsubscribe()
      void liveChat.stop()
    }
  }, [myId, queryClient, t])
}
