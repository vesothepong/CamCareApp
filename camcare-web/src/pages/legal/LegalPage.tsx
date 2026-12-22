import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { LanguageSwitch } from '@/components/layout/LanguageSwitch'
import { Logo } from '@/components/layout/Logo'
import { Card } from '@/components/ui/card'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { accountApi, type LegalKind } from '@/lib/account'
import { longDate, type Language } from '@/lib/format'

/** /privacy and /terms: open to anyone, in the chosen language, from the same text the iPhone app shows. */
export function LegalPage({ kind }: { kind: LegalKind }) {
  const { t, i18n } = useTranslation()
  const language: Language = i18n.language === 'km' ? 'km' : 'en'
  const doc = useQuery({ queryKey: ['legal', kind, language], queryFn: () => accountApi.legal(kind, language), staleTime: 60 * 60_000 })

  return (
    <div className="min-h-dvh bg-page">
      <header className="flex items-center justify-between gap-3 px-4 py-4 sm:px-8">
        <Link to="/" aria-label={t('legal.home')}><Logo /></Link>
        <LanguageSwitch />
      </header>
      <main id="main" className="mx-auto max-w-2xl px-4 pb-16">
        {doc.isPending ? (
          <div className="flex flex-col gap-3"><Skeleton className="h-10 w-2/3" /><Skeleton className="h-64" /></div>
        ) : doc.isError ? (
          <Card><ErrorState message={doc.error.message} onRetry={() => void doc.refetch()} /></Card>
        ) : (
          <article lang={doc.data.language}>
            <h1 className="text-[28px] font-semibold leading-tight text-ink">{doc.data.title}</h1>
            <p className="mt-2 text-[14px] text-muted">{t('legal.updated', { day: longDate(`${doc.data.updated}T12:00:00+07:00`, language) })}</p>
            <div className="mt-8 flex flex-col gap-7">
              {doc.data.sections.map((s) => (
                <section key={s.heading}>
                  <h2 className="text-[18px] font-semibold text-ink">{s.heading}</h2>
                  {s.body.split('\n').filter(Boolean).map((line) => (
                    <p key={line} className="mt-2 text-[16px] leading-[1.65] text-ink">{line}</p>
                  ))}
                </section>
              ))}
            </div>
            <nav aria-label={t('legal.other')} className="mt-12 flex flex-wrap gap-x-6 gap-y-2 border-t border-border/70 pt-5 text-[15px]">
              <Link to={kind === 'privacy' ? '/terms' : '/privacy'} className="inline-flex min-h-11 items-center font-medium text-primary-dark hover:underline">
                {t(kind === 'privacy' ? 'legal.terms' : 'legal.privacy')}
              </Link>
              <Link to="/" className="inline-flex min-h-11 items-center font-medium text-primary-dark hover:underline">{t('legal.home')}</Link>
            </nav>
          </article>
        )}
      </main>
    </div>
  )
}

/** Small links to the policies, under the sign-in card and in the help card. */
export function LegalLinks({ className }: { className?: string }) {
  const { t } = useTranslation()
  return (
    <span className={className ?? 'flex justify-center gap-5 text-[14px]'}>
      <Link to="/privacy" className="inline-flex min-h-11 items-center text-muted hover:text-ink hover:underline">{t('legal.privacy')}</Link>
      <Link to="/terms" className="inline-flex min-h-11 items-center text-muted hover:text-ink hover:underline">{t('legal.terms')}</Link>
    </span>
  )
}
