import { describe, expect, it } from 'vitest'
import en from './en.json'
import km from './km.json'

function keys(value: unknown, prefix = ''): string[] {
  if (typeof value !== 'object' || value === null) return [prefix]
  return Object.entries(value).flatMap(([key, child]) => keys(child, prefix ? `${prefix}.${key}` : key))
}

describe('translations', () => {
  it('has every English text in Khmer too', () => {
    expect(keys(km).sort()).toEqual(keys(en).sort())
  })
})
