import { useQuery } from '@tanstack/react-query'
import { setupApi } from '@/lib/setup'

export const servicesKey = ['provider-services'] as const
export const scheduleKey = ['provider-schedule'] as const

export const useServices = () => useQuery({ queryKey: servicesKey, queryFn: setupApi.services })
export const useSchedule = () => useQuery({ queryKey: scheduleKey, queryFn: setupApi.schedule })
