import { cn } from '@/lib/utils'
import { Qr } from './qr'

/** The official logo, once src/assets/khqr-center.png (or .svg) is added; until then the currency sign is shown. */
const logo = Object.values(import.meta.glob<string>('/src/assets/khqr-center.{png,svg}', { eager: true, query: '?url', import: 'default' }))[0]

/**
 * A payment card around a KHQR: who is paid, how much, and the code. Always light, so it scans from a dark screen too.
 * `amount` is what the code itself carries; leave it out for a code without an amount.
 */
export function KhqrCard({ code, name, amount, currency, label, className }: {
  code: string; name: string; amount?: number; currency?: string; label: string; className?: string
}) {
  const digits = currency === 'KHR' ? 0 : 2
  return (
    <div className={cn('w-60 overflow-hidden rounded-[20px] bg-white shadow-[0_8px_30px_rgba(40,70,140,0.16)]', className)}>
      <div className="bg-primary py-3 text-center text-[17px] font-bold tracking-wide text-white">KHQR</div>
      <div className="px-5 pt-4 pb-3.5">
        <p className="truncate text-[13px] font-medium text-[#5B6272]">{name}</p>
        {amount !== undefined && (
          <p className="text-[26px] leading-tight font-bold text-[#1E2230] tabular-nums">
            {amount.toLocaleString('en-US', { minimumFractionDigits: digits, maximumFractionDigits: digits })}
            <span className="ml-1.5 text-[13px] font-semibold">{currency}</span>
          </p>
        )}
      </div>
      <div className="border-t-2 border-dashed border-[#D9DEE8]" />
      <div className="relative">
        <Qr text={code} label={label} className="block w-full p-2" />
        {(logo || amount !== undefined) && (
          <span aria-hidden className="absolute top-1/2 left-1/2 grid size-9 -translate-x-1/2 -translate-y-1/2 place-items-center overflow-hidden rounded-full bg-white p-[3px]">
            {logo ? <img src={logo} alt="" className="size-full object-contain" /> : (
              <span className={cn('grid size-full place-items-center rounded-full bg-primary leading-none font-bold text-white', currency === 'KHR' ? 'text-[26px]' : 'text-[17px]')}>{currency === 'KHR' ? '៛' : '$'}</span>
            )}
          </span>
        )}
      </div>
    </div>
  )
}
