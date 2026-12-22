import { api, buildUrl, currentAccessToken, offlineError, problem } from './api'

// ---------- Help, policies and deleting an account (step 3) ----------

/** How to reach CamCare: set on the server (SUPPORT_TELEGRAM, SUPPORT_EMAIL, SUPPORT_HOURS), never a personal phone. */
export type Support = { available: boolean; telegram: string | null; telegramUrl: string | null; email: string | null; hours: string | null }

export type LegalKind = 'privacy' | 'terms'
export type LegalDocument = { kind: LegalKind; language: 'en' | 'km'; title: string; updated: string; sections: { heading: string; body: string }[] }

export type DeletionBlocker = { code: 'admin_account' | 'open_bookings' | 'refund_owed' | 'unpaid_earnings'; message: string; bookingCodes: string[] }
export type DeletionCheck = { canDelete: boolean; needsPassword: boolean; blockers: DeletionBlocker[] }

export const accountApi = {
  support: () => api<Support>('support', { auth: false }),
  legal: (kind: LegalKind, language: string) => api<LegalDocument>(`legal/${kind}`, { query: { lang: language }, auth: false }),
  deletion: () => api<DeletionCheck>('me/deletion'),
  /** Anonymises the account for good; every session ends. The password is asked of email accounts. */
  delete: (password: string | null) => api<void>('me/delete', { method: 'POST', body: { password, confirm: true } }),
}

export const supportKey = ['support'] as const
export const deletionKey = ['me', 'deletion'] as const

// ---------- Admin settings and exports ----------

export type CommissionChange = { ratePercent: number; since: string; changedBy: string | null; note: string | null }

export type PlatformSettings = {
  commissionRate: number
  commissionSince: string | null
  commissionHistory: CommissionChange[]
  freeCancelHours: number
  lateCancelFeePercent: number
  payoutSchedule: string
  payoutHoldDays: number
  support: Support
}

export const settingsApi = {
  get: () => api<PlatformSettings>('admin/settings'),
  setCommission: (ratePercent: number, note: string) => api<PlatformSettings>('admin/settings/commission', { method: 'PUT', body: { ratePercent, note } }),
}

export const adminSettingsKey = ['admin', 'settings'] as const

export type ExportKind = 'payouts-due' | 'payouts' | 'bookings'

/**
 * Downloads one of the admin CSV files. The file needs the admin's token, so it is fetched here and handed to the
 * browser as a download, rather than linked to directly. Dates are Phnom Penh days (yyyy-mm-dd), both included.
 */
export function downloadExport(kind: ExportKind, range?: { from?: string; to?: string }) {
  return downloadCsv(`admin/exports/${kind}.csv`, range, `camcare-${kind}.csv`)
}

/** Fetches a CSV with the signed-in person's token and saves it; returns the file's name. */
export async function downloadCsv(path: string, query: Record<string, string | undefined> | undefined, fallbackName: string) {
  const token = await currentAccessToken()
  const headers: Record<string, string> = { Accept: 'text/csv', 'X-CamCare-Client': 'web' }
  if (token) headers.Authorization = `Bearer ${token}`
  let response: Response
  try {
    response = await fetch(buildUrl(path, query), { headers, credentials: 'same-origin' })
  } catch {
    throw offlineError()
  }
  if (!response.ok) throw await problem(response)
  const name = /filename="?([^";]+)"?/.exec(response.headers.get('Content-Disposition') ?? '')?.[1] ?? fallbackName
  saveFile(await response.blob(), name)
  return name
}

function saveFile(blob: Blob, name: string) {
  if (typeof URL.createObjectURL !== 'function') return
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  link.href = url
  link.download = name
  document.body.appendChild(link)
  link.click()
  link.remove()
  setTimeout(() => URL.revokeObjectURL(url), 1000)
}
