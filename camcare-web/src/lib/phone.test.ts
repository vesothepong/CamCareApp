import { describe, expect, it } from 'vitest'
import { displayPhone, normalizePhone } from './phone'

describe('phone numbers', () => {
  it.each([
    ['012 345 678', '+85512345678'],
    ['+855 12 345 678', '+85512345678'],
    ['855 97 123 4567', '+855971234567'],
    ['097-123-4567', '+855971234567'],
  ])('accepts %s', (typed, expected) => expect(normalizePhone(typed)).toBe(expected))

  it.each(['', '123', '012 34', '012 345 678 901'])('refuses %j', (typed) => expect(normalizePhone(typed)).toBeNull())

  it('shows numbers the Cambodian way', () => {
    expect(displayPhone('+85512345678')).toBe('012 345 678')
    expect(displayPhone('+855971234567')).toBe('097 123 4567')
  })
})
