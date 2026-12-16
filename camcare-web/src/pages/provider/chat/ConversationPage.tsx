import { useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, ArrowUp, FileText, ImagePlus, WifiOff } from 'lucide-react'
import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useParams } from 'react-router'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { Spinner } from '@/components/ui/spinner'
import { StatusPill } from '@/components/ui/status-pill'
import { ApiError } from '@/lib/api'
import { chatApi, liveChat, mergeMessages, pageSize, preparePhoto, type ChatMessage, type ConversationSummary } from '@/lib/chat'
import { day, money, time, type Language } from '@/lib/format'
import { useSession } from '@/lib/session'
import { cn } from '@/lib/utils'
import { relativeDay } from './ChatPage'
import { conversationsKey, setOpenConversation, useConversations, useLive } from './live'

type Outgoing = { key: string; text?: string; photo?: Blob; preview?: string; error?: string }

/** One chat: messages with day headers, photos, quotation cards and "Seen", and a composer for text and photos. */
export function ConversationPage() {
  const { id = '' } = useParams()
  const { t } = useTranslation()
  const conversations = useConversations()
  const summary = conversations.data?.find((c) => c.id === id)
  if (conversations.isPending) return <Skeleton className="h-full min-h-96 rounded-[var(--radius-card)]" />
  if (!summary) return <Card><ErrorState message={conversations.error?.message ?? t('chat.missing')} onRetry={() => void conversations.refetch()} /></Card>
  return <Conversation key={id} summary={summary} />
}

function Conversation({ summary }: { summary: ConversationSummary }) {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const state = useSession()
  const myId = state.status === 'signedIn' ? state.me.id : ''
  const queryClient = useQueryClient()
  const live = useLive()
  const id = summary.id

  const [messages, setMessages] = useState<ChatMessage[]>([])
  const [loaded, setLoaded] = useState<'loading' | 'ready' | { error: string }>('loading')
  const [hasOlder, setHasOlder] = useState(false)
  const [loadingOlder, setLoadingOlder] = useState(false)
  const [outgoing, setOutgoing] = useState<Outgoing[]>([])
  const [draft, setDraft] = useState('')
  const [photoError, setPhotoError] = useState<string | null>(null)
  const scroller = useRef<HTMLDivElement>(null)
  const stickToBottom = useRef(true)
  const lastLinkRefresh = useRef(0)
  const fileInput = useRef<HTMLInputElement>(null)

  // Booking chats close when the booking ends; the backend says so when the chat is opened for the booking.
  const access = useQuery({
    queryKey: ['conversation-access', summary.bookingId],
    queryFn: () => chatApi.openForBooking(summary.bookingId!),
    enabled: !!summary.bookingId,
  })
  const canWrite = summary.bookingId ? access.data?.canWrite ?? true : true

  const markRead = useCallback(async () => {
    queryClient.setQueryData<ConversationSummary[]>(conversationsKey, (all) => all?.map((c) => (c.id === id ? { ...c, unread: 0 } : c)))
    try { await chatApi.markRead(id) } catch { /* the badge catches up on the next refresh */ }
  }, [id, queryClient])

  const loadLatest = useCallback(async () => {
    try {
      const latest = await chatApi.messages(id)
      setMessages((current) => mergeMessages(current, latest))
      setHasOlder((older) => (loaded === 'loading' ? latest.length === pageSize : older))
      setLoaded('ready')
    } catch (e) {
      setLoaded((l) => (l === 'loading' ? { error: e instanceof Error ? e.message : String(e) } : l))
    }
  }, [id, loaded])

  // First load, marking the chat read, and following live events while it is open.
  useEffect(() => {
    setOpenConversation(id)
    void loadLatest().then(() => markRead())
    const unsubscribe = liveChat.subscribe((event) => {
      if (event.type === 'message' && event.message.conversationId === id) {
        setMessages((current) => mergeMessages(current, [event.message]))
        if (event.message.senderId !== myId && document.visibilityState === 'visible') void markRead()
      } else if (event.type === 'read' && event.receipt.conversationId === id) {
        const read = new Set(event.receipt.messageIds)
        setMessages((current) => current.map((m) => (read.has(m.id) ? { ...m, readAt: event.receipt.readAt } : m)))
      } else if (event.type === 'reconnected') {
        void loadLatest()
      }
    })
    return () => {
      unsubscribe()
      setOpenConversation(null)
    }
    // Only when the chat changes: loadLatest changes after the first load, which must not restart the subscription.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [id, myId])

  // Keep the newest message in view, unless the person scrolled up to read older ones.
  useLayoutEffect(() => {
    const el = scroller.current
    if (el && stickToBottom.current) el.scrollTop = el.scrollHeight
  }, [messages, outgoing])

  async function loadOlder() {
    const oldest = messages[0]
    if (!oldest) return
    setLoadingOlder(true)
    stickToBottom.current = false
    const el = scroller.current
    const before = el ? el.scrollHeight - el.scrollTop : 0
    try {
      const older = await chatApi.messages(id, oldest.sentAt)
      setMessages((current) => mergeMessages(current, older))
      setHasOlder(older.length === pageSize)
      requestAnimationFrame(() => { if (el) el.scrollTop = el.scrollHeight - before })
    } finally {
      setLoadingOlder(false)
    }
  }

  async function deliver(item: Outgoing) {
    stickToBottom.current = true
    setOutgoing((all) => [...all.filter((o) => o.key !== item.key), { ...item, error: undefined }])
    try {
      const sent = item.photo ? await chatApi.sendPhoto(id, item.photo) : await chatApi.send(id, item.text!)
      setOutgoing((all) => all.filter((o) => o.key !== item.key))
      setMessages((current) => mergeMessages(current, [sent]))
    } catch (e) {
      setOutgoing((all) => all.map((o) => (o.key === item.key ? { ...o, error: e instanceof ApiError ? e.message : String(e) } : o)))
    }
  }

  function sendDraft() {
    const text = draft.trim()
    if (!text) return
    setDraft('')
    void deliver({ key: crypto.randomUUID(), text })
  }

  async function pickPhoto(file: File) {
    setPhotoError(null)
    const photo = await preparePhoto(file)
    if (!photo) { setPhotoError(t('chat.photoBad')); return }
    void deliver({ key: crypto.randomUUID(), photo, preview: URL.createObjectURL(photo) })
  }

  /** A photo link expired (they last 15 minutes): fetch fresh links, at most once a minute. */
  function refreshLinks() {
    if (Date.now() - lastLinkRefresh.current < 60_000) return
    lastLinkRefresh.current = Date.now()
    void loadLatest()
  }

  const lastSeenMine = [...messages].reverse().find((m) => m.senderId === myId && m.readAt)?.id

  return (
    <Card className="flex h-[calc(100dvh-11rem)] flex-col overflow-hidden lg:h-full">
      <header className="flex items-center gap-3 border-b border-border/70 px-3 py-2.5">
        <Link to="/provider/chat" className="grid size-11 place-items-center rounded-full hover:bg-neutral-tint lg:hidden" aria-label={t('chat.back')}>
          <ArrowLeft aria-hidden className="size-5" />
        </Link>
        <div className="min-w-0 flex-1">
          <h1 className="truncate text-[16px] font-semibold text-ink">{summary.otherPartyName}</h1>
          <p className="truncate text-[13px] text-muted">{summary.bookingCode ? t('chat.booking', { code: summary.bookingCode }) : t('chat.enquiry')}</p>
        </div>
        {summary.bookingId && (
          <Link to={`/provider/bookings/${summary.bookingId}`} aria-label={t('chat.openBooking')} className="inline-flex min-h-11 min-w-11 justify-center items-center gap-1.5 rounded-[var(--radius-field)] px-3 text-[14px] font-medium text-primary-dark hover:bg-primary-tint">
            <FileText aria-hidden className="size-4" /><span className="hidden sm:inline">{t('chat.openBooking')}</span>
          </Link>
        )}
      </header>

      <div ref={scroller} className="min-h-0 flex-1 overflow-y-auto bg-page/60 px-3 py-4 sm:px-5"
        onScroll={(e) => { const el = e.currentTarget; stickToBottom.current = el.scrollHeight - el.scrollTop - el.clientHeight < 80 }}
        role="log" aria-live="polite" aria-label={t('chat.title')}>
        {loaded === 'loading' ? (
          <div className="grid h-full place-items-center"><Spinner className="text-primary" /></div>
        ) : typeof loaded === 'object' ? (
          <ErrorState message={loaded.error} onRetry={() => { setLoaded('loading'); void loadLatest() }} />
        ) : (
          <ol className="flex flex-col gap-1.5">
            {hasOlder && (
              <li className="mb-2 flex justify-center">
                <Button size="sm" variant="secondary" className="min-h-11" disabled={loadingOlder} onClick={() => void loadOlder()}>
                  {loadingOlder ? <Spinner /> : t('chat.earlier')}
                </Button>
              </li>
            )}
            {messages.length === 0 && outgoing.length === 0 && (
              <li className="py-16 text-center">
                <p className="text-[16px] font-semibold text-ink">{t('chat.say')}</p>
                <p className="mt-1 text-[14px] text-muted">{t('chat.sayBody')}</p>
              </li>
            )}
            {messages.map((m, i) => {
              const newDay = i === 0 || dayKey(messages[i - 1].sentAt) !== dayKey(m.sentAt)
              return (
                <li key={m.id} className="flex flex-col">
                  {newDay && (
                    <h2 className="my-2 self-center rounded-full bg-neutral-tint px-3 py-1 text-[12px] font-medium text-muted">
                      {dayLabel(m.sentAt, language, t)}
                    </h2>
                  )}
                  <Message message={m} mine={m.senderId === myId} seen={m.id === lastSeenMine} bookingId={summary.bookingId}
                    language={language} onPhotoError={refreshLinks} />
                </li>
              )
            })}
            {outgoing.map((o) => (
              <li key={o.key} className="flex flex-col items-end gap-1 pl-12">
                {o.preview ? <img src={o.preview} alt="" className="max-h-60 rounded-[18px] opacity-70" />
                  : <p className="whitespace-pre-wrap rounded-[18px] rounded-br-md bg-primary/70 px-3.5 py-2 text-[15px] text-white">{o.text}</p>}
                {o.error ? (
                  <p role="alert" className="flex flex-wrap items-center justify-end gap-x-3 text-[13px] text-danger">
                    {t('chat.failed')} {o.error}
                    <button type="button" className="min-h-11 font-medium underline" onClick={() => void deliver(o)}>{t('chat.retry')}</button>
                    <button type="button" className="min-h-11 font-medium underline" onClick={() => setOutgoing((all) => all.filter((x) => x.key !== o.key))}>{t('chat.remove')}</button>
                  </p>
                ) : <p className="text-[12px] text-muted">{t('chat.sending')}</p>}
              </li>
            ))}
          </ol>
        )}
      </div>

      {!live && loaded === 'ready' && (
        <p role="status" className="flex items-center justify-center gap-2 bg-warning-tint px-3 py-1.5 text-[13px] text-warning">
          <WifiOff aria-hidden className="size-4" />{t('chat.reconnecting')}
        </p>
      )}

      {canWrite ? (
        <form className="flex items-end gap-2 border-t border-border/70 bg-surface p-2.5 pb-[calc(0.625rem+env(safe-area-inset-bottom))]"
          onSubmit={(e) => { e.preventDefault(); sendDraft() }}>
          <input ref={fileInput} type="file" accept="image/jpeg,image/png,image/heic,image/webp" className="sr-only" tabIndex={-1} aria-hidden
            onChange={(e) => { const f = e.target.files?.[0]; if (f) void pickPhoto(f); e.target.value = '' }} />
          <Button variant="ghost" size="icon" className="text-primary" aria-label={t('chat.sendPhoto')} onClick={() => fileInput.current?.click()}>
            <ImagePlus />
          </Button>
          <div className="min-w-0 flex-1">
            <label htmlFor="chat-draft" className="sr-only">{t('chat.placeholder')}</label>
            <textarea id="chat-draft" rows={1} value={draft} placeholder={t('chat.placeholder')} maxLength={2000}
              aria-describedby="chat-hint"
              onChange={(e) => setDraft(e.target.value)}
              onKeyDown={(e) => { if (e.key === 'Enter' && !e.shiftKey && !e.nativeEvent.isComposing) { e.preventDefault(); sendDraft() } }}
              className="field-sizing-content max-h-36 min-h-11 w-full resize-none rounded-[22px] border-[1.5px] border-border bg-page px-4 py-2.5 text-[15px] text-ink focus-visible:border-primary focus-visible:outline-none focus-visible:ring-3 focus-visible:ring-primary/25" />
            <p id="chat-hint" className="sr-only">{t('chat.enterHint')}</p>
            {photoError && <p role="alert" className="px-2 pt-1 text-[13px] text-danger">{photoError}</p>}
          </div>
          <Button type="submit" size="icon" className="rounded-full" disabled={!draft.trim()} aria-label={t('chat.send')}>
            <ArrowUp />
          </Button>
        </form>
      ) : (
        <p className="border-t border-border/70 bg-surface p-4 text-center text-[14px] text-muted">{t('chat.closed')}</p>
      )}
    </Card>
  )
}

function Message({ message, mine, seen, bookingId, language, onPhotoError }: {
  message: ChatMessage
  mine: boolean
  seen: boolean
  bookingId: string | null
  language: Language
  onPhotoError: () => void
}) {
  const { t } = useTranslation()
  const [broken, setBroken] = useState(false)

  if (message.kind === 'system') {
    return <p className="my-1 self-center px-6 text-center text-[13px] text-muted">{message.body}</p>
  }

  if (message.kind === 'quotation' && message.quotation) {
    const q = message.quotation
    return (
      <div className={cn('my-1 w-full max-w-xs rounded-[var(--radius-control)] border border-border/70 bg-surface p-3.5', mine ? 'self-end' : 'self-start')}>
        <div className="flex items-center justify-between gap-2">
          <span className="text-[13px] font-medium text-primary-dark">{t('chat.quotationCard', { n: q.versionNo })}</span>
          <StatusPill kind={q.status === 'accepted' ? 'done' : q.status === 'pending' ? 'waiting' : q.status === 'revision_requested' ? 'active' : 'ended'}>
            {t(`quotation.statuses.${q.status}`)}
          </StatusPill>
        </div>
        <p className="mt-1.5 text-[20px] font-semibold text-ink">{money(q.total, q.currency, language)}</p>
        {message.body && <p className="mt-1 text-[14px] text-muted">{message.body}</p>}
        {bookingId && <Link to={`/provider/bookings/${bookingId}`} className="mt-2 inline-flex min-h-11 items-center text-[14px] font-medium text-primary-dark hover:underline">{t('chat.openBooking')} →</Link>}
        <p className="text-[11px] text-muted">{time(message.sentAt, language)}</p>
      </div>
    )
  }

  return (
    <div className={cn('flex max-w-[85%] flex-col gap-0.5 sm:max-w-[70%]', mine ? 'self-end items-end' : 'self-start items-start')}>
      {message.kind === 'photo' && message.photoUrl && (
        broken ? (
          <p className="rounded-[18px] bg-neutral-tint px-4 py-6 text-[13px] text-muted">{t('chat.photoFailed')}</p>
        ) : (
          <a href={message.photoUrl} target="_blank" rel="noopener noreferrer" aria-label={t('chat.openPhoto')}>
            <img src={message.photoUrl} alt={message.body ?? t('chat.photo')} loading="lazy"
              className="max-h-72 w-auto rounded-[18px] border border-border/60 bg-neutral-tint object-cover"
              onError={() => { setBroken(true); onPhotoError() }} />
          </a>
        )
      )}
      {(message.kind === 'text' || (message.kind === 'photo' && message.body)) && (
        <p className={cn('whitespace-pre-wrap break-words px-3.5 py-2 text-[15px]',
          mine ? 'rounded-[18px] rounded-br-md bg-primary text-white' : 'rounded-[18px] rounded-bl-md border border-border/70 bg-surface text-ink')}>
          {message.body}
        </p>
      )}
      <p className="text-[11px] text-muted">
        <span className="sr-only">{mine ? t('chat.you') : ''} </span>
        {time(message.sentAt, language)}{seen && ` · ${t('chat.seen')}`}
      </p>
    </div>
  )
}

const dayKey = (iso: string) => new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Phnom_Penh' }).format(new Date(iso))

function dayLabel(iso: string, language: Language, t: (key: string) => string) {
  if (dayKey(iso) === dayKey(new Date().toISOString())) return t('chat.today')
  const label = relativeDay(iso, language, t)
  return label.includes(':') ? day(iso, language) : label
}
