import { useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { bookingsApi } from '@/lib/bookings'

export const providerBookingsKey = (language: string) => ['provider-bookings', language] as const

/** The provider's bookings, checked again every 30 seconds so new requests show up without reloading. */
export function useProviderBookings() {
  const { i18n } = useTranslation()
  return useQuery({
    queryKey: providerBookingsKey(i18n.language),
    queryFn: () => bookingsApi.listForProvider(i18n.language),
    refetchInterval: 30_000,
  })
}

/** The current time, updated every 30 seconds, for countdowns. */
export function useNow(intervalMs = 30_000) {
  const [now, setNow] = useState(() => new Date())
  useEffect(() => {
    const timer = setInterval(() => setNow(new Date()), intervalMs)
    return () => clearInterval(timer)
  }, [intervalMs])
  return now
}
