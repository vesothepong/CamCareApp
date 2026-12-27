import type { ProblemKind, ProblemOption } from './money'

export const minProblemText = 10
export const maxProblemText = 2000

/** The first thing that is missing in the provider's report, or null when it can be sent. */
export function problemProblem(kind: ProblemKind | null, text: string, hasPhoto: boolean): 'kind' | 'text' | 'photo' | null {
  if (!kind) return 'kind'
  if (text.trim().length < minProblemText) return 'text'
  if (kind !== 'cant_do' && !hasPhoto) return 'photo'
  return null
}

/** The choices with what can be picked now: the server's answer may be minutes old while the page stays open. */
export function openOptions(options: ProblemOption[], now: Date) {
  return options.map((o) => ({ ...o, allowed: o.allowed || (o.from !== null && now >= new Date(o.from)) }))
}
