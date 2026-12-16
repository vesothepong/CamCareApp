import { useRegisterSW } from 'virtual:pwa-register/react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'

/** When a new version is deployed, offer to reload instead of switching under the person's feet mid-task. */
export function UpdatePrompt() {
  const { t } = useTranslation()
  const {
    needRefresh: [needRefresh, setNeedRefresh],
    updateServiceWorker,
  } = useRegisterSW()

  if (!needRefresh) return null
  return (
    <div role="status" className="fixed inset-x-3 bottom-20 z-50 mx-auto flex max-w-md items-center gap-3 rounded-[var(--radius-control)] bg-ink px-4 py-3 text-white shadow-lg lg:bottom-6">
      <p className="flex-1 text-sm">{t('pwa.updateReady')}</p>
      <Button size="sm" variant="ghost" className="text-white hover:bg-white/10" onClick={() => setNeedRefresh(false)}>
        {t('pwa.later')}
      </Button>
      <Button size="sm" onClick={() => void updateServiceWorker(true)}>
        {t('pwa.reload')}
      </Button>
    </div>
  )
}
