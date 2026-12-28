import { keepPreviousData, useInfiniteQuery, useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { bookingsApi, pastPageSize } from '@/lib/bookings'

/** The first part of every key below, so a change to a booking refreshes all of its lists. */
export const providerBookingsKey = (language: string) => ['provider-bookings', language] as const

/** Everything that is still going on, checked again every 30 seconds so new requests show up without reloading. */
export function useProviderBookings() {
  const { i18n } = useTranslation()
  return useQuery({
    queryKey: providerBookingsKey(i18n.language),
    queryFn: () => bookingsApi.listOpen(i18n.language),
    refetchInterval: 30_000,
  })
}

/** Finished and closed bookings, loaded only when they are looked at, and more of them on request. */
export function usePastBookings(enabled: boolean) {
  const { i18n } = useTranslation()
  return useInfiniteQuery({
    queryKey: [...providerBookingsKey(i18n.language), 'past'],
    queryFn: ({ pageParam }) => bookingsApi.listPast(i18n.language, pageParam),
    initialPageParam: 1,
    getNextPageParam: (last) => (last.page * pastPageSize < last.total ? last.page + 1 : undefined),
    enabled,
  })
}

export function useFinishedBookings() {
  const { i18n } = useTranslation()
  return useQuery({
    queryKey: [...providerBookingsKey(i18n.language), 'finished'],
    queryFn: () => bookingsApi.listFinished(i18n.language),
    placeholderData: keepPreviousData,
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
