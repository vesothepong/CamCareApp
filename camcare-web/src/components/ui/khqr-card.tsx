import lettering from '@/assets/khqr-logo.svg'
import { cn } from '@/lib/utils'
import { Qr } from './qr'

/** Bakong's round logo, if src/assets/khqr-center.png (or .svg) is added. Their own payment card has none. */
const centre = Object.values(import.meta.glob<string>('/src/assets/khqr-center.{png,svg}', { eager: true, query: '?url', import: 'default' }))[0]

/**
 * A payment card around a KHQR: who is paid, how much, and the code. It follows "KHQR - digital payment", the card in
 * Bakong's design files for businesses. Always light, so it scans from a dark screen too.
 * `amount` is what the code itself carries; leave it out for a code without an amount.
 */
export function KhqrCard({ code, name, amount, currency, label, className }: {
  code: string; name: string; amount?: number; currency?: string; label: string; className?: string
}) {
  const digits = currency === 'KHR' ? 0 : 2
  return (
    <div className={cn('w-72 max-w-full overflow-hidden rounded-[20px] bg-white text-left text-black shadow-[0_0_24px_rgba(0,0,0,0.16)]', className)}>
      <div className="grid h-[50px] place-items-center bg-[#E21A1A]">
        <img src={lettering} alt="KHQR" className="h-[15px]" />
      </div>
      <div className="relative px-10 pt-5 pb-4">
        <span aria-hidden className="absolute top-[-0.5px] right-0 size-6 bg-[#E21A1A] [clip-path:polygon(0_0,100%_0,100%_100%)]" />
        <p className="truncate text-[13px]">{name}</p>
        {amount !== undefined && (
          <p className="text-[26px] leading-tight font-bold tabular-nums">
            {amount.toLocaleString('en-US', { minimumFractionDigits: digits, maximumFractionDigits: digits })}
            <span className="ml-2 text-[13px] font-normal">{currency}</span>
          </p>
        )}
      </div>
      <div className="border-t border-dashed border-black/50" />
      <div className="relative p-6">
        <Qr text={code} label={label} className="block w-full" />
        {centre && (
          <img src={centre} alt="" className="absolute top-1/2 left-1/2 size-9 -translate-x-1/2 -translate-y-1/2 rounded-full bg-white object-contain p-[3px]" />
        )}
      </div>
    </div>
  )
}
