import { describe, expect, it } from 'vitest'
import { booking } from '@/test/bookingData'
import { groupBookings } from '@/pages/provider/bookings/BookingsPage'
import { cambodiaIso, canCancel, canStartNow, deadline, isSameCambodiaDay, minutesLeft, needsProvider } from './bookings'

describe('booking rules for providers', () => {
  it('gives a request 2 hours to answer, a payment 15 minutes, a confirmation 48 hours', () => {
    expect(deadline(booking())!.toISOString()).toBe('2026-12-16T05:00:00.000Z')
    expect(deadline(booking({ status: 'payment_pending', statusChangedAt: '2026-12-16T03:00:00Z' }))!.toISOString()).toBe('2026-12-16T03:15:00.000Z')
    expect(deadline(booking({ status: 'awaiting_confirmation', statusChangedAt: '2026-12-16T03:00:00Z' }))!.toISOString()).toBe('2026-12-18T03:00:00.000Z')
    expect(deadline(booking({ status: 'paid' }))).toBeNull()
    expect(minutesLeft(new Date('2026-12-16T05:00:00Z'), new Date('2026-12-16T04:58:30Z'))).toBe(2)
    expect(minutesLeft(new Date('2026-12-16T05:00:00Z'), new Date('2026-12-16T06:00:00Z'))).toBe(0)
  })

  it('lets a paid job start from one hour before its time', () => {
    const paid = booking({ status: 'paid', scheduledStart: '2026-12-18T02:00:00Z' })
    expect(canStartNow(paid, new Date('2026-12-18T00:59:00Z'))).toBe(false)
    expect(canStartNow(paid, new Date('2026-12-18T01:00:00Z'))).toBe(true)
    expect(canStartNow(booking({ status: 'requested' }), new Date('2026-12-18T02:00:00Z'))).toBe(false)
  })

  it('allows cancelling only until payment', () => {
    expect(canCancel(booking({ status: 'payment_pending' }))).toBe(true)
    expect(canCancel(booking({ status: 'paid' }))).toBe(false)
  })

  it('puts the provider\'s next steps under "To do", the customer\'s under "Waiting"', () => {
    const groups = groupBookings([
      booking({ id: 'r', status: 'requested' }),
      booking({ id: 'q', status: 'accepted', bookingType: 'quote_based' }),
      booking({ id: 'f', status: 'accepted', bookingType: 'fixed_price' }),
      booking({ id: 'p', status: 'payment_pending' }),
      booking({ id: 'w', status: 'in_progress' }),
      booking({ id: 'c', status: 'completed' }),
    ])
    expect(groups.action.map((b) => b.id).sort()).toEqual(['q', 'r', 'w'])
    expect(groups.waiting.map((b) => b.id).sort()).toEqual(['f', 'p'])
    expect(groups.past.map((b) => b.id)).toEqual(['c'])
    expect(needsProvider(booking({ status: 'quoted', bookingType: 'quote_based' }))).toBe(false)
  })

  it('reads times typed by the provider as Cambodia time', () => {
    expect(new Date(cambodiaIso('2026-12-18', '09:30')).toISOString()).toBe('2026-12-18T02:30:00.000Z')
    expect(isSameCambodiaDay('2026-12-17T18:00:00Z', new Date('2026-12-18T05:00:00Z'))).toBe(true) // 01:00 on the 18th in Phnom Penh
  })
})
