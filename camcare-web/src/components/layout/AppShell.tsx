import * as Dialog from '@radix-ui/react-dialog'
import { LogOut, Menu, X } from 'lucide-react'
import { Suspense, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { NavLink, Outlet, useNavigate } from 'react-router'
import { AlertBell } from './AlertBell'
import { LanguageSwitch } from './LanguageSwitch'
import { Logo } from './Logo'
import { navigation, type Area, type NavItem } from './nav'
import { displayPhone } from '@/lib/phone'
import { session, useSession, type Me } from '@/lib/session'
import { useMyApplication } from '@/pages/provider/application/useMyApplication'
import { useQuery } from '@tanstack/react-query'
import { adminApi, pendingKey } from '@/lib/admin'
import { RefusedNotices } from '@/pages/provider/chat/RefusedNotices'
import { useChatLiveBridge, useUnreadChats } from '@/pages/provider/chat/live'
import { Skeleton } from '@/components/ui/states'
import { cn } from '@/lib/utils'

/**
 * The frame around every signed-in page.
 * Desktop and tablet: a sidebar on the left. Phone: a top bar and a bottom tab bar (providers mostly work from phones),
 * with the remaining pages under "More".
 */
export function AppShell({ area }: { area: Area }) {
  const { t } = useTranslation()
  const items = navigation[area]
  const areaName = t(area === 'provider' ? 'app.provider' : 'app.admin')
  const unreadChats = useUnreadChats(area === 'provider')
  const pendingApplications = useQuery({ queryKey: pendingKey, queryFn: adminApi.pendingApplications, enabled: area === 'admin', refetchInterval: 60_000 })
  const badges: Record<string, number> = { '/provider/chat': unreadChats, '/admin/applications': pendingApplications.data?.length ?? 0 }

  return (
    <div className="min-h-dvh bg-page">
      {area === 'provider' && <><ChatBridge /><RefusedNotices /></>}
      <a href="#main" className="sr-only focus:not-sr-only focus:fixed focus:left-3 focus:top-3 focus:z-50 focus:rounded-lg focus:bg-surface focus:px-4 focus:py-2">
        {t('app.skipToContent')}
      </a>

      {/* Sidebar, from 1024px */}
      <aside className="fixed inset-y-0 left-0 z-30 hidden w-64 flex-col border-r border-border/70 bg-surface lg:flex">
        <div className="flex items-center justify-between gap-2 py-4 pl-5 pr-3">
          <Logo area={areaName} />
          {area === 'provider' && <AlertBell />}
        </div>
        <nav aria-label={t('nav.main')} className="flex-1 overflow-y-auto px-3">
          <ul className="flex flex-col gap-1">
            {items.map((item) => (
              <li key={item.to}>
                <SideLink item={item} badge={badges[item.to]} />
              </li>
            ))}
          </ul>
        </nav>
        <div className="flex flex-col gap-3 border-t border-border/70 p-4">
          <LanguageSwitch />
          <Account area={area} />
        </div>
      </aside>

      {/* Top bar, below 1024px */}
      <header className="sticky top-0 z-20 flex items-center justify-between border-b border-border/70 bg-surface/95 px-4 py-2.5 backdrop-blur lg:hidden">
        <Logo area={areaName} />
        <div className="flex items-center">
          {area === 'provider' && <AlertBell />}
          <MoreMenu items={items} area={area} />
        </div>
      </header>

      <main id="main" tabIndex={-1} className="pb-24 lg:pb-0 lg:pl-64 focus:outline-none">
        <div className="mx-auto w-full max-w-6xl px-4 py-5 sm:px-6 lg:px-8 lg:py-8">
          <Suspense fallback={<Skeleton className="h-72 rounded-[var(--radius-card)]" />}><Outlet /></Suspense>
        </div>
      </main>

      {/* Bottom tab bar, below 1024px */}
      <nav aria-label={t('nav.main')} className="fixed inset-x-0 bottom-0 z-20 border-t border-border/70 bg-surface pb-[env(safe-area-inset-bottom)] lg:hidden">
        <ul className="grid grid-cols-4">
          {items.filter((item) => item.primary).map((item) => (
            <li key={item.to}>
              <NavLink
                to={item.to}
                end={item.to.split('/').length === 2}
                className={({ isActive }) =>
                  cn('flex min-h-14 flex-col items-center justify-center gap-0.5 px-1 text-[11px] font-medium', isActive ? 'text-primary' : 'text-muted')
                }
              >
                <span className="relative">
                  <item.icon aria-hidden className="size-[22px]" />
                  {!!badges[item.to] && <Badge count={badges[item.to]} label={badgeLabels[item.to]} className="absolute -right-2.5 -top-1.5" />}
                </span>
                <span className="line-clamp-1">{t(`nav.${item.short ?? item.label}`)}</span>
              </NavLink>
            </li>
          ))}
        </ul>
      </nav>
    </div>
  )
}

/** Opens the live chat connection for the provider area and keeps the unread count fresh. */
function ChatBridge() {
  useChatLiveBridge()
  return null
}

/** A small count bubble; screen readers hear "3 unread" with the link's name. */
const badgeLabels: Record<string, string> = { '/provider/chat': 'nav.unread', '/admin/applications': 'nav.waiting' }

function Badge({ count, label = 'nav.unread', className }: { count: number; label?: string; className?: string }) {
  const { t } = useTranslation()
  return (
    <span className={cn('grid h-[18px] min-w-[18px] place-items-center rounded-full bg-danger px-1 text-[11px] font-semibold leading-none text-white ring-2 ring-surface', className)}>
      <span aria-hidden>{count > 99 ? '99+' : count}</span>
      <span className="sr-only">{t(label, { count })}</span>
    </span>
  )
}

function SideLink({ item, onNavigate, badge }: { item: NavItem; onNavigate?: () => void; badge?: number }) {
  const { t } = useTranslation()
  return (
    <NavLink
      to={item.to}
      end={item.to.split('/').length === 2}
      onClick={onNavigate}
      className={({ isActive }) =>
        cn(
          'flex min-h-11 items-center gap-3 rounded-[var(--radius-field)] px-3 text-[15px] font-medium transition-colors duration-150',
          isActive ? 'bg-primary-tint text-primary-dark' : 'text-ink hover:bg-neutral-tint',
        )
      }
    >
      <item.icon aria-hidden className="size-5" />
      <span className="flex-1">{t(`nav.${item.label}`)}</span>
      {!!badge && <Badge count={badge} label={badgeLabels[item.to]} />}
    </NavLink>
  )
}

/** On phones: every page and the language switch, in a panel from the right. */
function MoreMenu({ items, area }: { items: NavItem[]; area: Area }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)

  return (
    <Dialog.Root open={open} onOpenChange={setOpen}>
      <Dialog.Trigger className="grid size-11 place-items-center rounded-full text-ink hover:bg-neutral-tint" aria-label={t('nav.menu')}>
        <Menu aria-hidden className="size-6" />
      </Dialog.Trigger>
      <Dialog.Portal>
        <Dialog.Overlay className="fixed inset-0 z-40 bg-ink/40" />
        <Dialog.Content className="fixed inset-y-0 right-0 z-50 flex w-[min(20rem,86vw)] flex-col bg-surface shadow-xl focus:outline-none">
          <div className="flex items-center justify-between px-4 py-3">
            <Dialog.Title className="text-base font-semibold text-ink">{t('nav.menu')}</Dialog.Title>
            <Dialog.Close className="grid size-11 place-items-center rounded-full hover:bg-neutral-tint" aria-label={t('common.close')}>
              <X aria-hidden className="size-5" />
            </Dialog.Close>
          </div>
          <Dialog.Description className="sr-only">{t('nav.main')}</Dialog.Description>
          <nav aria-label={t('nav.main')} className="flex-1 overflow-y-auto px-3">
            <ul className="flex flex-col gap-1">
              {items.map((item) => (
                <li key={item.to}>
                  <SideLink item={item} onNavigate={() => setOpen(false)} />
                </li>
              ))}
            </ul>
          </nav>
          <div className="flex flex-col gap-3 border-t border-border/70 p-4 pb-[calc(1rem+env(safe-area-inset-bottom))]">
            <LanguageSwitch />
            <Account area={area} />
          </div>
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  )
}

/** Who is signed in, and signing out. */
function Account({ area }: { area: Area }) {
  const state = useSession()
  const navigate = useNavigate()
  if (state.status !== 'signedIn') return null
  const { me } = state
  return <AccountRow area={area} me={me} onSignOut={async () => {
    await session.signOut()
    navigate(area === 'admin' ? '/admin/sign-in' : '/sign-in', { replace: true })
  }} />
}

function AccountRow({ area, me, onSignOut }: { area: Area; me: Me; onSignOut: () => Promise<void> }) {
  const { t } = useTranslation()
  // In the provider area the business name is the one that matters; the application is already loaded by the gate.
  const application = useMyApplication(area === 'provider')
  const name = (area === 'provider' && application.data?.businessName) || me.displayName
  const detail = me.email ?? (me.phone ? displayPhone(me.phone) : '')

  return (
    <div className="flex items-center gap-3">
      <span aria-hidden className="grid size-10 shrink-0 place-items-center rounded-full bg-primary-tint text-[15px] font-semibold text-primary-dark">
        {(name || '?').charAt(0).toUpperCase()}
      </span>
      <div className="min-w-0 flex-1">
        <p className="truncate text-[14px] font-medium text-ink">{name}</p>
        {detail && <p className="truncate text-[12px] text-muted">{detail}</p>}
      </div>
      <button
        type="button"
        onClick={() => void onSignOut()}
        className="grid size-11 shrink-0 place-items-center rounded-full text-muted hover:bg-neutral-tint hover:text-ink"
        aria-label={t('common.signOut')}
        title={t('common.signOut')}
      >
        <LogOut aria-hidden className="size-5" />
      </button>
    </div>
  )
}
