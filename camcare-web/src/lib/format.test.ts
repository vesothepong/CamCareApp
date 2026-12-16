import { describe, expect, it } from 'vitest'
import { apiDate, day, money, time } from './format'

describe('format', () => {
  it('shows dollars with cents and riel without', () => {
    expect(money(75, 'USD')).toBe('$75.00')
    expect(money(120000, 'KHR')).toBe('120,000 ៛')
  })

  it('always uses Cambodia time, whatever the computer is set to', () => {
    // 01:30 UTC is 08:30 in Phnom Penh (UTC+7).
    expect(time('2026-12-18T01:30:00Z')).toBe('08:30')
    expect(day('2026-12-17T20:00:00Z')).toContain('18')
    expect(apiDate(new Date('2026-12-17T20:00:00Z'))).toBe('2026-12-18')
  })
})
