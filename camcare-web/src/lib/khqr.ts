/** The name and bank inside a KHQR, so a person can check the code is theirs. The server checks the code itself. */
export function khqrOwner(text: string): { name: string; bank: string } | null {
  if (!text.startsWith('000201')) return null
  const outer = fields(text)
  const account = outer.get('29') ?? outer.get('30')
  const name = outer.get('59')?.trim()
  if (!account || !name) return null
  const inner = fields(account)
  return { name, bank: inner.get('02') ?? inner.get('00') ?? '' }
}

/** Each field is a 2-digit tag, a 2-digit length and the value. */
function fields(text: string) {
  const found = new Map<string, string>()
  let i = 0
  while (i + 4 <= text.length) {
    const length = Number(text.slice(i + 2, i + 4))
    if (!Number.isInteger(length) || i + 4 + length > text.length) break
    found.set(text.slice(i, i + 2), text.slice(i + 4, i + 4 + length))
    i += 4 + length
  }
  return found
}

/** Reads the QR code in a picture, in the browser: only the code's text is sent to CamCare, never the picture. Null when none is found. */
export async function readQr(file: Blob): Promise<string | null> {
  const [{ default: jsQR }, picture] = await Promise.all([import('jsqr'), createImageBitmap(file)])
  try {
    // A code can be too fine or too coarse at one size, so try a few.
    for (const longest of [1000, 1800, 500]) {
      const scale = Math.min(1, longest / Math.max(picture.width, picture.height))
      const canvas = document.createElement('canvas')
      canvas.width = Math.max(1, Math.round(picture.width * scale))
      canvas.height = Math.max(1, Math.round(picture.height * scale))
      const context = canvas.getContext('2d', { willReadFrequently: true })
      if (!context) return null
      context.fillStyle = '#FFFFFF'
      context.fillRect(0, 0, canvas.width, canvas.height)
      context.drawImage(picture, 0, 0, canvas.width, canvas.height)
      const { data, width, height } = context.getImageData(0, 0, canvas.width, canvas.height)
      const code = jsQR(data, width, height)
      if (code?.data) return code.data
    }
    return null
  } finally {
    picture.close()
  }
}
