import QRCode from 'qrcode'

/**
 * A QR code drawn as one sharp shape on white, with the empty border scanners need. Level Q can still be read with a
 * quarter of it hidden, which leaves plenty of room for a small mark in the centre.
 */
export function Qr({ text, label, className }: { text: string; label: string; className?: string }) {
  const { size, data } = QRCode.create(text, { errorCorrectionLevel: 'Q' }).modules
  const border = 4
  let path = ''
  data.forEach((dark, i) => {
    if (dark) path += `M${(i % size) + border} ${Math.floor(i / size) + border}h1v1h-1z`
  })
  return (
    <svg role="img" aria-label={label} viewBox={`0 0 ${size + border * 2} ${size + border * 2}`} shapeRendering="crispEdges" className={className}>
      <rect width="100%" height="100%" fill="#FFFFFF" />
      <path d={path} fill="#000000" />
    </svg>
  )
}
