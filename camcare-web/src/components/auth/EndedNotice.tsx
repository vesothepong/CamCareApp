import { useTranslation } from 'react-i18next'
import { useLocation } from 'react-router'
import type { EndReason } from '@/lib/session'

/** On a sign-in page: why the person was just signed out (the session ran out, the account was suspended or deleted). */
export function EndedNotice() {
  const { t } = useTranslation()
  const state = useLocation().state as { expired?: boolean; ended?: EndReason } | null
  const reason: EndReason | undefined = state?.ended ?? (state?.expired ? 'expired' : undefined)
  if (!reason) return null
  const tone = reason === 'deleted' ? 'bg-neutral-tint text-ink' : reason === 'suspended' ? 'bg-danger-tint text-danger' : 'bg-warning-tint text-warning'
  return (
    <p role="status" className={`rounded-[var(--radius-field)] px-3.5 py-2.5 text-[14px] ${tone}`}>
      {t(`auth.ended.${reason}`)}
    </p>
  )
}
