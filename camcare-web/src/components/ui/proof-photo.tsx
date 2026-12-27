import { useState } from 'react'
import { useTranslation } from 'react-i18next'

/**
 * A photo behind a link that works for 15 minutes. The page may fetch a new link every minute; the picture keeps the one it
 * loaded with, and only takes the newest when that one no longer opens.
 */
export function ProofPhoto({ url, label }: { url: string; label: string }) {
  const { t } = useTranslation()
  const [shown, setShown] = useState(url)
  const [failed, setFailed] = useState<string | null>(null)
  if (failed === url) return <p className="mt-2 text-[13px] text-muted">{t('chat.photoFailed')}</p>
  return (
    <a href={url} target="_blank" rel="noopener noreferrer" aria-label={`${label}. ${t('chat.openPhoto')}`} className="mt-2 inline-block">
      <img src={shown} alt={label} className="size-28 rounded-[var(--radius-field)] bg-neutral-tint object-cover"
        onError={() => { if (shown === url) setFailed(url); else setShown(url) }} />
    </a>
  )
}
