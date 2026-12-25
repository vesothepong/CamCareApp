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

/** "16:35" in Cambodia time, the form that time boxes and the API work with. People see it through clock(). */
export const time24 = (date: Date | string) =>
  new Intl.DateTimeFormat('en-GB', { timeZone: cambodiaZone, hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }).format(new Date(date))

/** "16:35" as people read it: "4:35 PM", the same in both languages, like the iOS app. The space never breaks the line. */
export function clock(hhmm: string): string {
  const hour = Number(hhmm.slice(0, 2))
  return `${hour % 12 || 12}:${hhmm.slice(3, 5)}\u00a0${hour < 12 ? 'AM' : 'PM'}`
}

/** "4:35 PM" in Cambodia time. */
export const time: (date: Date | string, language?: Language) => string = (date) => clock(time24(date))

/**
 * Khmer month and weekday names. Written here because Chrome has no Khmer dates: it falls back to the computer's
 * language, so a Khmer page would show "December". Safari has them; this way every browser shows the same.
 */
const khmerMonths = ['មករា', 'កុម្ភៈ', 'មីនា', 'មេសា', 'ឧសភា', 'មិថុនា', 'កក្កដា', 'សីហា', 'កញ្ញា', 'តុលា', 'វិច្ឆិកា', 'ធ្នូ']
const khmerWeekdays: Record<string, string> = { Sun: 'អាទិត្យ', Mon: 'ច័ន្ទ', Tue: 'អង្គារ', Wed: 'ពុធ', Thu: 'ព្រហស្បតិ៍', Fri: 'សុក្រ', Sat: 'សៅរ៍' }

export type DateParts = { weekday?: 'long' | 'short'; day?: 'numeric'; month?: 'long' | 'short'; year?: 'numeric' }

/** Formats the asked parts of a date in English or Khmer. Khmer months have no short form, so `short` gives the full name. */
export function dateText(date: Date | string, language: Language, parts: DateParts, timeZone = cambodiaZone): string {
  const at = new Date(date)
  if (language === 'en') return new Intl.DateTimeFormat('en-GB', { ...parts, timeZone }).format(at)
  const found = new Intl.DateTimeFormat('en-US', { timeZone, weekday: 'short', day: 'numeric', month: 'numeric', year: 'numeric' }).formatToParts(at)
  const part = (type: string) => found.find((f) => f.type === type)?.value ?? ''
  return [
    parts.weekday && `ថ្ងៃ${khmerWeekdays[part('weekday')]}`,
    parts.day && part('day'),
    parts.month && khmerMonths[Number(part('month')) - 1],
    parts.year && part('year'),
  ].filter(Boolean).join(' ')
}

export function day(date: Date | string, language: Language = 'en'): string {
  return dateText(date, language, { weekday: 'long', day: 'numeric', month: 'long' })
}

/** "16 Dec" in Cambodia time, for tight rows. */
export function shortDay(date: Date | string, language: Language = 'en'): string {
  return dateText(date, language, { day: 'numeric', month: 'short' })
}

/** "2026-12-18" in Cambodia time, the form the API takes for a day. */
export function apiDate(date: Date): string {
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone: cambodiaZone, year: 'numeric', month: '2-digit', day: '2-digit' }).format(date)
  return parts
}

/** "22 December 2026" in Cambodia time, for dates that may be in another year (policy updates, rate changes). */
export function longDate(date: Date | string, language: Language = 'en'): string {
  return dateText(date, language, { day: 'numeric', month: 'long', year: 'numeric' })
}
