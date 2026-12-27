import { describe, expect, it } from 'vitest'
import { openOptions, problemProblem } from './problem'

describe('problem report', () => {
  it('says what is missing first', () => {
    expect(problemProblem(null, '', false)).toBe('kind')
    expect(problemProblem('cant_repair', '  too short ', true)).toBe('text')
    expect(problemProblem('cant_repair', 'The compressor is broken', false)).toBe('photo')
    expect(problemProblem('cant_repair', 'The compressor is broken', true)).toBeNull()
    expect(problemProblem('cant_do', 'My motorbike broke down', false)).toBeNull()
  })

  it('opens a choice when its time comes, even while the page stays open', () => {
    const option = { kind: 'customer_absent' as const, allowed: false, refund: 32, providerKeeps: 8, from: '2026-12-20T02:00:00Z' }
    expect(openOptions([option], new Date('2026-12-20T01:59:00Z'))[0].allowed).toBe(false)
    expect(openOptions([option], new Date('2026-12-20T02:00:00Z'))[0].allowed).toBe(true)
  })
})
