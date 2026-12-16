import { useQuery } from '@tanstack/react-query'
import { providerApi } from '@/lib/provider'

export const myApplicationKey = ['my-application'] as const

/** This person's provider application (null when they have not applied). Checked again every minute while pending. */
export function useMyApplication(enabled = true) {
  return useQuery({
    queryKey: myApplicationKey,
    enabled,
    queryFn: providerApi.myApplication,
    refetchInterval: (query) => (query.state.data?.status === 'pending' ? 60_000 : false),
  })
}
