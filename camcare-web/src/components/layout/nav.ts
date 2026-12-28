import {
  BadgeCheck, Banknote, Download, CalendarCheck, CreditCard, Flag, HandCoins, LayoutDashboard, MessageCircle, Settings, Shapes, ShieldCheck, Star, Users, Wrench,
  type LucideIcon,
} from 'lucide-react'

export type Area = 'provider' | 'admin'

export type NavItem = {
  to: string
  /** i18n key under "nav". */
  label: string
  /** A shorter key for the phone's bottom bar, where space is tight (Khmer words run long). */
  short?: string
  icon: LucideIcon
  /** Shown in the phone's bottom bar (at most 4; the rest go under "More"). */
  primary?: boolean
}

export const navigation: Record<Area, NavItem[]> = {
  provider: [
    { to: '/provider', label: 'overview', icon: LayoutDashboard, primary: true },
    { to: '/provider/bookings', label: 'bookings', icon: CalendarCheck, primary: true },
    { to: '/provider/chat', label: 'chat', icon: MessageCircle, primary: true },
    { to: '/provider/services', label: 'services', short: 'servicesShort', icon: Wrench, primary: true },
    { to: '/provider/earnings', label: 'earnings', icon: Banknote },
    { to: '/provider/reviews', label: 'reviews', icon: Star },
    { to: '/provider/settings', label: 'settings', icon: Settings },
  ],
  admin: [
    { to: '/admin', label: 'overview', icon: LayoutDashboard, primary: true },
    { to: '/admin/applications', label: 'applicationsShort', icon: BadgeCheck, primary: true },
    { to: '/admin/bookings', label: 'bookings', icon: CalendarCheck, primary: true },
    { to: '/admin/money', label: 'money', short: 'moneyShort', icon: HandCoins, primary: true },
    { to: '/admin/categories', label: 'categories', icon: Shapes },
    { to: '/admin/payments', label: 'payments', icon: CreditCard },
    { to: '/admin/users', label: 'users', icon: Users },
    { to: '/admin/checks', label: 'checks', icon: ShieldCheck },
    { to: '/admin/reports', label: 'reports', icon: Flag },
    { to: '/admin/reviews', label: 'reviews', icon: Star },
    { to: '/admin/exports', label: 'exports', icon: Download },
    { to: '/admin/settings', label: 'settings', icon: Settings },
  ],
}
