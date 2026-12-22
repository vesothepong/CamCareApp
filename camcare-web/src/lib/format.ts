/** Money, dates and times the way the iOS app shows them: bookings happen in Phnom Penh, so always Cambodia time. */

export const cambodiaZone = 'Asia/Phnom_Penh'

export type Language = 'en' | 'km'

const locales: Record<Language, string> = { en: 'en-GB', km: 'km-KH' }

export function money(amount: number, currency: string, language: Language = 'en'): string {
  if (currency === 'KHR') {
    return `${new Intl.NumberFormat(locales[language], { maximumFractionDigits: 0 }).format(amount)} ៛`
  }
  return new Intl.NumberFormat('en-US', { style: 'currency', currency }).format(amount)
}

export function time(date: Date | string, language: Language = 'en'): string {
  return new Intl.DateTimeFormat(locales[language], { timeZone: cambodiaZone, hour: '2-digit', minute: '2-digit' }).format(new Date(date))
}

export function day(date: Date | string, language: Language = 'en'): string {
  return new Intl.DateTimeFormat(locales[language], { timeZone: cambodiaZone, weekday: 'long', day: 'numeric', month: 'long' }).format(new Date(date))
}

/** "16 Dec" in Cambodia time, for tight rows. */
export function shortDay(date: Date | string, language: Language = 'en'): string {
  return new Intl.DateTimeFormat(locales[language], { timeZone: cambodiaZone, day: 'numeric', month: 'short' }).format(new Date(date))
}

/** "2026-12-18" in Cambodia time, the form the API takes for a day. */
export function apiDate(date: Date): string {
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone: cambodiaZone, year: 'numeric', month: '2-digit', day: '2-digit' }).format(date)
  return parts
}

/** "22 December 2026" in Cambodia time, for dates that may be in another year (policy updates, rate changes). */
export function longDate(date: Date | string, language: Language = 'en'): string {
  return new Intl.DateTimeFormat(locales[language], { timeZone: cambodiaZone, day: 'numeric', month: 'long', year: 'numeric' }).format(new Date(date))
}
