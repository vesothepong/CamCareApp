import { describe, expect, it } from 'vitest'
import { apiDate, day, longDate, money, shortDay, time } from './format'

describe('format', () => {
  it('shows dollars with cents and riel without', () => {
    expect(money(75, 'USD')).toBe('$75.00')
    expect(money(120000, 'KHR')).toBe('120,000 ៛')
  })

  it('always uses Cambodia time, whatever the computer is set to', () => {
    // 01:30 UTC is 08:30 in Phnom Penh (UTC+7).
    expect(time('2026-12-18T01:30:00Z')).toBe('8:30\u00a0AM')
    expect(day('2026-12-17T20:00:00Z')).toContain('18')
    expect(apiDate(new Date('2026-12-17T20:00:00Z'))).toBe('2026-12-18')
  })
})

describe('Khmer dates', () => {
  // Chrome has no Khmer dates, so these names are CamCare's own; the test holds in every browser.
  it('writes Khmer weekdays and months, in Cambodia time', () => {
    const late = '2026-12-27T18:00:00Z' // Monday 01:00 in Phnom Penh
    expect(day(late, 'km')).toBe('ថ្ងៃច័ន្ទ 28 ធ្នូ')
    expect(longDate(late, 'km')).toBe('28 ធ្នូ 2026')
    expect(shortDay('2026-01-05T03:00:00Z', 'km')).toBe('5 មករា')
    expect(time(late, 'km')).toBe('1:00\u00a0AM')
  })
})
