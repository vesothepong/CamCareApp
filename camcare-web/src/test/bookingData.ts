import type { Booking } from '@/lib/bookings'

export function booking(extra: Partial<Booking> = {}): Booking {
  return {
    id: 'b1', code: 'CC-1001', status: 'requested', bookingType: 'fixed_price', serviceId: 's1', customerId: 'c1', providerId: 'p1',
    addressLine: null, addressDistrict: 'Daun Penh', latitude: null, longitude: null, problemDescription: 'The AC drips water.',
    scheduledStart: '2026-12-18T02:00:00Z', scheduledEnd: '2026-12-18T04:00:00Z',
    total: 25, currency: 'USD', commissionAmount: null, providerEarnings: null, cancelReason: null,
    createdAt: '2026-12-16T03:00:00Z', statusChangedAt: '2026-12-16T03:00:00Z',
    serviceTitle: 'Standard clean', otherPartyName: 'Dara Sok', ...extra,
  }
}
