import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from '@microsoft/signalr'
import { api, currentAccessToken } from './api'
import type { ExtraWork } from './extraWork'
import type { BookingStatus, QuotationLine, QuotationStatus } from './bookings'

export type MessageKind = 'text' | 'photo' | 'system' | 'quotation'

/** A price in the chat, as it is now. */
export type PriceCard = {
  versionId: string
  bookingId: string | null
  versionNo: number
  total: number
  currency: string
  status: QuotationStatus
  validUntil: string
  lines: QuotationLine[]
  jobStart: string | null
  jobEnd: string | null
  bookingStatus: BookingStatus | null
  /** Set when the price waits for an answer and is for another time: the time the customer knows. */
  previousStart?: string | null
  /** With previousStart: only the time changed. */
  samePrice?: boolean
}

/** A price request in the chat, as it is now. It never holds the address. */
export type RequestCard = {
  bookingId: string
  bookingCode: string
  status: BookingStatus
  serviceTitle: string | null
  serviceTitleKm: string | null
  problem: string | null
  district: string
  distanceKm: number | null
  start: string | null
  end: string | null
  respondBy: string | null
  /** How many providers got the same request, and whether it closed because the customer paid another one. */
  askedProviders?: number
  choseAnother?: boolean
}

/** One chat message (REST answers and the live "message" event have the same shape). */
export type ChatMessage = {
  id: string
  conversationId: string
  senderId: string
  kind: MessageKind
  body: string | null
  /** A private link that stops working after 15 minutes; load the messages again for a fresh one. */
  photoUrl: string | null
  quotation: PriceCard | null
  /** The booking of a price request's card, and of the photos sent with it. */
  bookingId?: string | null
  request?: RequestCard | null
  /** Set on the card of extra work asked for during a job. */
  extra?: ExtraWork | null
  sentAt: string
  readAt: string | null
}

export type ReadReceipt = { conversationId: string; readerId: string; messageIds: string[]; readAt: string }

export type ConversationSummary = {
  id: string
  bookingId: string | null
  bookingCode: string | null
  customerId: string
  providerId: string
  otherPartyName: string
  lastMessage: string | null
  lastMessageAt: string | null
  unread: number
  createdAt: string
}

export type Conversation = { id: string; bookingId: string | null; customerId: string; providerId: string; canWrite: boolean; createdAt: string }

export const pageSize = 30
export const maxPhotoBytes = 5 * 1024 * 1024

export const chatApi = {
  list: () => api<{ items: ConversationSummary[]; total: number }>('conversations', { query: { page: 1, pageSize: 50 } }).then((p) => p.items),
  /** Newest first, like the backend; pass the oldest sentAt you have for earlier ones. */
  messages: (id: string, before?: string) => api<ChatMessage[]>(`conversations/${id}/messages`, { query: { limit: pageSize, before } }),
  send: (id: string, body: string) => api<ChatMessage>(`conversations/${id}/messages`, { method: 'POST', body: { body } }),
  sendPhoto: (id: string, photo: Blob, caption?: string) => {
    const form = new FormData()
    form.append('photo', photo, 'photo.jpg')
    if (caption) form.append('caption', caption)
    return api<ChatMessage>(`conversations/${id}/photos`, { method: 'POST', body: form })
  },
  markRead: (id: string) => api<ReadReceipt>(`conversations/${id}/read`, { method: 'POST' }),
  /** The chat of a booking, created the first time either side opens it. */
  openForBooking: (bookingId: string) => api<Conversation>(`bookings/${bookingId}/conversation`, { method: 'POST' }),
}

/** Adds messages to a list, replacing ones already there (a fresh photo link, a quotation's new status), oldest first. */
export function mergeMessages(current: ChatMessage[], incoming: ChatMessage[]) {
  const byId = new Map(current.map((m) => [m.id, m]))
  for (const m of incoming) byId.set(m.id, m)
  return [...byId.values()].sort((a, b) => a.sentAt.localeCompare(b.sentAt))
}

/**
 * The photos of a price request belong on its card. Gives them per booking, and the messages without them; photos whose
 * card is on an earlier page stay where they are.
 */
export function withRequestPhotos(messages: ChatMessage[]) {
  const cards = new Set(messages.filter((m) => m.request).map((m) => m.bookingId))
  const onCard = (m: ChatMessage) => m.kind === 'photo' && !!m.bookingId && cards.has(m.bookingId)
  const photos = new Map<string, string[]>()
  for (const m of messages) if (onCard(m) && m.photoUrl) photos.set(m.bookingId!, [...(photos.get(m.bookingId!) ?? []), m.photoUrl])
  return { shown: messages.filter((m) => !onCard(m)), photos }
}

const notes: [RegExp, string][] = [
  [/^Asked for a new price\.$/, 'newPrice'],
  [/^Accepted the price: (.+)\.$/, 'accepted'],
  [/^Said no to the price: (.+)\.$/, 'refused'],
  [/^Paid (.+) in CamCare\. The provider can now see the address\.$/, 'paid'],
  [/^The provider took another booking for this time\.$/, 'taken'],
  [/^Paid (.+) for the extra work\. The provider can start it\.$/, 'extraPaid'],
  [/^Only the first job, no extra work\.$/, 'extraDeclined'],
  [/^Took back the extra work\.$/, 'extraTakenBack'],
  [/^The customer chose another provider\.$/, 'choseAnother'],
  [/^Can't do this job: ([^]+)$/, 'cantDo'],
  [/^Can't do this job\. The customer gets the full (.+) back\.$/, 'reportedCantDo'],
  [/^Reported a problem: it can't be repaired\.$/, 'reportedCantRepair'],
  [/^Reported a problem: the customer isn't home or says no\.$/, 'reportedAbsent'],
  [/^Agreed\. Refund: (.+)\.$/, 'reportAgreed'],
  [/^Doesn't agree with the report\. CamCare decides\.$/, 'reportNotAgreed'],
  [/^Says that nobody came\.$/, 'nobodyCame'],
  [/^Says that they came\. CamCare decides\.$/, 'saidCame'],
  [/^Didn't come\. The customer gets the full (.+) back\.$/, 'didntCome'],
  [/^Nobody said if this job was done, so CamCare checks it\.$/, 'checked'],
]

/** Cards, as the server writes them for the chat list. */
const cards: [RegExp, string][] = [
  [/^Asked for a price: ([^]+)$/, 'asked'],
  [/^Price: (\$?[\d.,]+(?: KHR)?)$/, 'price'],
  [/^New price: (\$?[\d.,]+(?: KHR)?)$/, 'priceAgain'],
]

/** The short notes the backend writes into a chat, in the person's language. Anything else stays as written. */
export function noteText(body: string, t: (key: string, values: { value: string }) => string) {
  return translated(notes, body, t)
}

/** The price a customer said no to, when that is what this note says. */
export function refusedPrice(body: string | null) {
  return /^Said no to the price: (.+)\.$/.exec(body ?? '')?.[1] ?? null
}

/** The last message in the chat list: the same notes, and what a request or a price card says. */
export function previewText(body: string, t: (key: string, values: { value: string }) => string) {
  return translated([...notes, ...cards], body, t)
}

function translated(known: [RegExp, string][], body: string, t: (key: string, values: { value: string }) => string) {
  for (const [pattern, key] of known) {
    const found = pattern.exec(body)
    if (found) return t(`chat.notes.${key}`, { value: found[1] ?? '' })
  }
  return body
}

/** What the chat list shows as the last message. */
export function previewOf(message: ChatMessage, words: { photo: string; quotation: string }) {
  if (message.kind === 'photo') return words.photo
  if (message.kind === 'quotation') return words.quotation
  return message.body ?? ''
}

/**
 * Gets a picked photo ready to send: at most 1600 px on its long side as a JPEG under 5 MB (the iOS app does the same).
 * Drawing it again also drops the photo's hidden data; the backend cleans it a second time anyway.
 */
export async function preparePhoto(file: File): Promise<Blob | null> {
  if (!file.type.startsWith('image/')) return null
  try {
    const bitmap = await createImageBitmap(file)
    const scale = Math.min(1, 1600 / Math.max(bitmap.width, bitmap.height))
    const canvas = document.createElement('canvas')
    canvas.width = Math.round(bitmap.width * scale)
    canvas.height = Math.round(bitmap.height * scale)
    canvas.getContext('2d')!.drawImage(bitmap, 0, 0, canvas.width, canvas.height)
    for (const quality of [0.8, 0.65, 0.5]) {
      const blob = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, 'image/jpeg', quality))
      if (blob && blob.size <= maxPhotoBytes) return blob
    }
    return null
  } catch {
    return null
  }
}

export type ChatEvent = { type: 'message'; message: ChatMessage } | { type: 'read'; receipt: ReadReceipt } | { type: 'reconnected' }
type Listener = (event: ChatEvent) => void

/**
 * The one live connection to /hubs/chat for this browser tab. The hub only pushes ("message" and "read");
 * sending goes through the REST routes. It reconnects by itself, and tells listeners to catch up afterwards.
 */
class LiveChat {
  private connection: HubConnection | null = null
  private listeners = new Set<Listener>()
  private stateListeners = new Set<() => void>()
  private live = false
  private wanted = false

  isLive = () => this.live

  subscribe(listener: Listener) {
    this.listeners.add(listener)
    return () => this.listeners.delete(listener)
  }

  onStateChange = (listener: () => void) => {
    this.stateListeners.add(listener)
    return () => this.stateListeners.delete(listener)
  }

  async start() {
    this.wanted = true
    if (this.connection) return
    let connection: HubConnection
    try {
      connection = new HubConnectionBuilder()
        .withUrl(new URL('/hubs/chat', window.location.origin).href, { accessTokenFactory: async () => (await currentAccessToken()) ?? '' })
        .withAutomaticReconnect([0, 2_000, 5_000, 10_000, 30_000, 30_000, 60_000])
        .configureLogging(LogLevel.None)
        .build()
    } catch {
      return
    }
    connection.on('message', (message: ChatMessage) => this.emit({ type: 'message', message }))
    connection.on('read', (receipt: ReadReceipt) => this.emit({ type: 'read', receipt }))
    connection.onreconnecting(() => this.setLive(false))
    connection.onreconnected(() => {
      this.setLive(true)
      this.emit({ type: 'reconnected' })
    })
    connection.onclose(() => this.setLive(false))
    this.connection = connection
    try {
      await connection.start()
      if (this.connection === connection) this.setLive(true)
    } catch {
      // The backend may be restarting; try again in a while. Pages still work without live updates.
      if (this.connection === connection) this.connection = null
      setTimeout(() => { if (this.wanted && !this.connection) void this.start() }, 15_000)
    }
  }

  async stop() {
    this.wanted = false
    const connection = this.connection
    this.connection = null
    this.setLive(false)
    if (connection && connection.state !== HubConnectionState.Disconnected) await connection.stop()
  }

  private setLive(live: boolean) {
    this.live = live
    this.stateListeners.forEach((l) => l())
  }

  private emit(event: ChatEvent) {
    this.listeners.forEach((l) => l(event))
  }
}

export const liveChat = new LiveChat()
