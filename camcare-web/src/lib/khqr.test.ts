import jsQR from 'jsqr'
import QRCode from 'qrcode'
import { describe, expect, it } from 'vitest'
import { khqrOwner } from './khqr'

const khqr = '00020101021129450013srey_pov@aclb01095556667770211ACLEDA Bank53038405802KH5908SREY POV6010Phnom Penh6304ABCD'

describe('khqr', () => {
  it('reads whose code it is, and refuses anything else', () => {
    expect(khqrOwner(khqr)).toEqual({ name: 'SREY POV', bank: 'ACLEDA Bank' })
    expect(khqrOwner('https://example.com')).toBeNull()
    expect(khqrOwner('000201')).toBeNull()
    expect(khqrOwner('000201xx99')).toBeNull()
  })

  it('a drawn code reads back the same', () => {
    const { size, data } = QRCode.create(khqr, { errorCorrectionLevel: 'M' }).modules
    const [scale, border] = [4, 4]
    const side = (size + border * 2) * scale
    const pixels = new Uint8ClampedArray(side * side * 4).fill(255)
    for (let y = 0; y < size * scale; y++) for (let x = 0; x < size * scale; x++) {
      if (data[Math.floor(y / scale) * size + Math.floor(x / scale)]) pixels.fill(0, ((y + border * scale) * side + x + border * scale) * 4, ((y + border * scale) * side + x + border * scale) * 4 + 3)
    }
    expect(jsQR(pixels, side, side)?.data).toBe(khqr)
  })
})
