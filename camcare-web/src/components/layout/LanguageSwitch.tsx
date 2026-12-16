import { Languages } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { setLanguage } from '@/i18n'
import { session } from '@/lib/session'
import { cn } from '@/lib/utils'

/** English / ខ្មែរ as a two-option switch; each name is written in its own language so anyone can find theirs. */
export function LanguageSwitch({ className }: { className?: string }) {
  const { t, i18n } = useTranslation()
  const current = i18n.language === 'km' ? 'km' : 'en'
  const choose = (language: 'en' | 'km') => {
    setLanguage(language)
    // Signed in: remember it on the account too, so texts and other devices follow. Best effort.
    if (session.snapshot().status === 'signedIn') void session.updateMe({ language }).catch(() => undefined)
  }

  return (
    <div role="group" aria-label={t('language.label')} className={cn('flex items-center gap-1 rounded-full bg-neutral-tint p-1', className)}>
      <Languages aria-hidden className="mx-1.5 size-4 text-muted" />
      {(['en', 'km'] as const).map((language) => (
        <button
          key={language}
          type="button"
          lang={language}
          aria-pressed={current === language}
          onClick={() => choose(language)}
          className={cn(
            'min-h-9 rounded-full px-3 text-[13px] font-medium transition-colors duration-150',
            current === language ? 'bg-surface text-primary-dark shadow-sm' : 'text-muted hover:text-ink',
          )}
        >
          {t(`language.${language}`)}
        </button>
      ))}
    </div>
  )
}
