import { MessagesSquare } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { NavLink, Outlet, useParams } from 'react-router'
import { Card } from '@/components/ui/card'
import { EmptyState, ErrorState, Skeleton } from '@/components/ui/states'
import { StatusPill } from '@/components/ui/status-pill'
import { previewText, refusedPrice, type ConversationSummary } from '@/lib/chat'
import { day, time, type Language } from '@/lib/format'
import { cn } from '@/lib/utils'
import { useConversations } from './live'

/**
 * /provider/chat and /provider/chat/:id. From 1024px the list and the open chat sit side by side;
 * on phones the list and the chat are separate screens.
 */
export function ChatPage() {
  const { t } = useTranslation()
  const { id } = useParams()
  const conversations = useConversations()

  return (
    <div className="lg:grid lg:h-[calc(100dvh-4rem)] lg:grid-cols-[20rem_1fr] lg:gap-4">
      <section aria-label={t('chat.title')} className={cn('flex min-h-0 flex-col', id && 'hidden lg:flex')}>
        <h1 className="mb-4 text-[22px] font-semibold text-ink sm:text-[26px]">{t('chat.title')}</h1>
        {conversations.isPending ? (
          <div className="flex flex-col gap-2">{[0, 1, 2].map((i) => <Skeleton key={i} className="h-18" />)}</div>
        ) : conversations.isError ? (
          <Card><ErrorState message={conversations.error.message} onRetry={() => void conversations.refetch()} /></Card>
        ) : conversations.data.length === 0 ? (
          <Card><EmptyState icon={MessagesSquare} title={t('chat.empty')} body={t('chat.emptyBody')} /></Card>
        ) : (
          <Card className="min-h-0 flex-1 overflow-y-auto">
            <ul className="divide-y divide-border/60">
              {conversations.data.map((c) => <li key={c.id}><ConversationRow summary={c} /></li>)}
            </ul>
          </Card>
        )}
      </section>
      <div className={cn('min-h-0', !id && 'hidden lg:block')}>
        {id ? <Outlet /> : (
          <Card className="hidden h-full place-items-center lg:grid">
            <EmptyState icon={MessagesSquare} title={t('chat.pick')} />
          </Card>
        )}
      </div>
    </div>
  )
}

function ConversationRow({ summary }: { summary: ConversationSummary }) {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const when = summary.lastMessageAt ? relativeDay(summary.lastMessageAt, language, t) : ''
  const unread = summary.unread > 0
  return (
    <NavLink to={`/provider/chat/${summary.id}`}
      className={({ isActive }) => cn('flex min-h-18 items-center gap-3 px-4 py-3 transition-colors hover:bg-page', isActive && 'bg-primary-tint/60')}>
      <span aria-hidden className="grid size-11 shrink-0 place-items-center rounded-full bg-primary-tint text-[16px] font-semibold text-primary-dark">
        {summary.otherPartyName.charAt(0).toUpperCase()}
      </span>
      <span className="min-w-0 flex-1">
        <span className="flex items-baseline justify-between gap-2">
          <span className={cn('truncate text-[15px] text-ink', unread ? 'font-semibold' : 'font-medium')}>{summary.otherPartyName}</span>
          <span className={cn('shrink-0 text-[12px]', unread ? 'font-semibold text-primary-dark' : 'text-muted')}>{when}</span>
        </span>
        <span className="flex items-center justify-between gap-2">
          <span className={cn('truncate text-[14px]', unread ? 'text-ink' : 'text-muted')}>
            {summary.lastMessage ? previewText(summary.lastMessage, t) : (summary.lastMessageAt ? t('chat.photo') : t('chat.noMessages'))}
          </span>
          {unread && (
            <span className="grid min-w-5 shrink-0 place-items-center rounded-full bg-primary px-1.5 text-[12px] font-semibold text-white">
              <span className="sr-only">{t('nav.unread', { count: summary.unread })}</span>
              <span aria-hidden>{summary.unread > 99 ? '99+' : summary.unread}</span>
            </span>
          )}
        </span>
        {refusedPrice(summary.lastMessage) && <StatusPill kind="problem" className="my-1">{t('chat.refused.tag')}</StatusPill>}
        <span className="block truncate text-[12px] text-muted">{summary.bookingCode ? t('chat.booking', { code: summary.bookingCode }) : t('chat.enquiry')}</span>
      </span>
    </NavLink>
  )
}

/** "14:05" today, "Yesterday", or the day, in Cambodia time. */
export function relativeDay(iso: string, language: Language, t: (key: string) => string, now = new Date()) {
  const key = (d: Date) => new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Phnom_Penh' }).format(d)
  const then = new Date(iso)
  if (key(then) === key(now)) return time(iso, language)
  if (key(then) === key(new Date(now.getTime() - 864e5))) return t('chat.yesterday')
  return day(iso, language)
}
