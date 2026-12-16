/**
 * Turns what someone typed into a Cambodian mobile number in international form, or null.
 * "012 345 678", "+855 12 345 678" and "855 97 123 4567" all work (the same rules as the iOS app).
 */
export function normalizePhone(raw: string): string | null {
  let digits = raw.replace(/\D/g, '')
  if (digits.startsWith('855')) digits = digits.slice(3)
  if (digits.startsWith('0')) digits = digits.slice(1)
  if (digits.length < 8 || digits.length > 9) return null
  return `+855${digits}`
}

/** "+85512345678" as "012 345 678", the way people write it in Cambodia. */
export function displayPhone(phone: string): string {
  const local = `0${phone.replace(/^\+855/, '')}`
  return `${local.slice(0, 3)} ${local.slice(3, 6)} ${local.slice(6)}`
}
