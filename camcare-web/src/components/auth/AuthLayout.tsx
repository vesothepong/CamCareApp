import { LanguageSwitch } from '@/components/layout/LanguageSwitch'
import { Logo } from '@/components/layout/Logo'
import { Card } from '@/components/ui/card'
import { LegalLinks } from '@/pages/legal/LegalPage'

/** The frame of the sign-in pages: logo and language on top, one centred card. */
export function AuthLayout({ children, footer, wide }: { children: React.ReactNode; footer?: React.ReactNode; wide?: boolean }) {
  return (
    <div className="flex min-h-dvh flex-col bg-page">
      <header className="flex items-center justify-between gap-3 px-4 py-4 sm:px-8">
        <Logo />
        <LanguageSwitch />
      </header>
      <main id="main" className="flex flex-1 items-start justify-center px-4 pb-10 pt-4 sm:items-center sm:pt-0">
        <div className={wide ? 'w-full max-w-2xl' : 'w-full max-w-md'}>
          {wide ? children : <Card className="p-6 sm:p-8">{children}</Card>}
          {footer && <div className="mt-5 text-center text-[15px]">{footer}</div>}
          <LegalLinks className="mt-3 flex justify-center gap-5 text-[14px]" />
        </div>
      </main>
    </div>
  )
}
