import { Check, ChevronDown } from 'lucide-react'
import { useId, useLayoutEffect, useRef, useState } from 'react'
import { clock } from '@/lib/format'
import { cn } from '@/lib/utils'
import { Label } from './label'

const box = 'min-h-12 w-full rounded-[var(--radius-field)] border-[1.5px] border-border bg-surface px-3 text-[15px] text-ink tabular-nums focus-visible:border-primary focus-visible:outline-none focus-visible:ring-3 focus-visible:ring-primary/25'
const rowHeight = 40
const maxRows = 5
const heightOf = (rows: number) => rows * rowHeight + 8

/** Phones and tablets have their own time list, small and made for a thumb. */
const touch = () => typeof window.matchMedia === 'function' && window.matchMedia('(pointer: coarse)').matches

/** "00:00", "00:30" … "23:30": customers book on the half hour, so times are set on it too. */
const halfHours = Array.from({ length: 48 }, (_, i) => `${String(Math.floor(i / 2)).padStart(2, '0')}:${i % 2 ? '30' : '00'}`)

/** The half hours to choose from; an end only offers times after its start. */
export function timesFor(value: string, after?: string) {
  // The current value always stays in the list, even when a later start has just made it wrong: the form then says so.
  const times = halfHours.filter((x) => x === value || !after || x > after)
  return times.includes(value) ? times : [...times, value].sort()
}

/**
 * The time that typed digits mean, as an index in the list: "8" is 8:00 AM, "5" is 5:00 PM, "830" is 8:30 AM, and "17"
 * is 5:00 PM too. 1 to 5 mean the afternoon, when people work; if one half of the day is not in the list, the other is
 * taken. -1 when nothing fits.
 */
export function typedTime(options: string[], digits: string) {
  const split = digits.length > 2 ? digits.length - 2 : digits.length
  const hour = Number(digits.slice(0, split))
  const minutes = digits.slice(split) || '00'
  const hours = hour > 12 || hour === 0 ? [hour] : hour === 12 ? [12, 0] : hour < 6 ? [hour + 12, hour] : [hour, hour + 12]
  for (const h of hours) {
    const at = options.indexOf(`${String(h).padStart(2, '0')}:${minutes}`)
    if (at >= 0) return at
  }
  return -1
}

/** The same time in the other half of the day, for the A and P keys. */
function inHalf(options: string[], time: string, afternoon: boolean) {
  const hour = (Number(time.slice(0, 2)) % 12) + (afternoon ? 12 : 0)
  return options.indexOf(`${String(hour).padStart(2, '0')}${time.slice(2)}`)
}

/**
 * Picks a time from a short list under the box: up to five rows show and the rest scroll inside it. (A plain select opens as
 * tall as the screen on a computer.) It opens at the current time, and typing jumps to a time. Values are "17:00";
 * people see "5:00 PM".
 */
export function TimeSelect({ label, value, options, onChange, className, showLabel = false }: {
  /** Read out by screen readers, and shown above the box with showLabel. */
  label: string; showLabel?: boolean; value: string; options: string[]; onChange: (value: string) => void; className?: string
}) {
  const id = useId()
  const [native] = useState(touch)
  const [open, setOpen] = useState(false)
  const [place, setPlace] = useState({ up: false, rows: maxRows })
  const [active, setActive] = useState(0)
  const button = useRef<HTMLButtonElement>(null)
  const list = useRef<HTMLUListElement>(null)
  const typed = useRef({ digits: '', at: 0 })

  // Keeps the marked time in the middle of the list, without moving the page.
  useLayoutEffect(() => {
    if (open && list.current) list.current.scrollTop = (active - Math.floor(place.rows / 2)) * rowHeight
  }, [open, active, place.rows])

  if (native) {
    return (
      <div className={cn('flex flex-col gap-1.5', className)}>
        {showLabel && <Label htmlFor={`${id}-box`}>{label}</Label>}
        <select id={`${id}-box`} aria-label={showLabel ? undefined : label} value={value} onChange={(e) => onChange(e.target.value)} className={box}>
          {options.map((o) => <option key={o} value={o}>{clock(o)}</option>)}
        </select>
      </div>
    )
  }

  function show(at = options.indexOf(value)) {
    const rect = button.current?.getBoundingClientRect()
    if (rect) {
      // Inside a dialog the list is cut off at the dialog's edge, so that edge counts and not the screen's.
      const edge = button.current?.closest('[role="dialog"]')?.getBoundingClientRect() ?? { top: 0, bottom: window.innerHeight }
      const rowsIn = (space: number) => Math.min(maxRows, Math.floor((space - 20) / rowHeight))
      const below = rowsIn(Math.min(edge.bottom, window.innerHeight) - rect.bottom)
      const above = rowsIn(rect.top - Math.max(edge.top, 0))
      const up = below < maxRows && above > below
      setPlace({ up, rows: Math.max(3, up ? above : below) })
    }
    setActive(Math.max(0, at))
    setOpen(true)
  }

  function choose(index: number) {
    setOpen(false)
    typed.current.digits = '' // the next digits start a new time
    if (options[index] && options[index] !== value) onChange(options[index])
  }

  function onKeyDown(e: React.KeyboardEvent) {
    if (e.ctrlKey || e.metaKey || e.altKey) return
    if (/^\d$/.test(e.key)) {
      const now = Date.now()
      typed.current = { digits: now - typed.current.at < 1200 ? typed.current.digits + e.key : e.key, at: now }
      const at = typedTime(options, typed.current.digits)
      if (at < 0) return
      if (open) setActive(at)
      else show(at)
      return
    }
    if (open && /^[ap]$/i.test(e.key)) {
      const at = inHalf(options, options[active], e.key.toLowerCase() === 'p')
      if (at >= 0) setActive(at)
      return
    }
    if (e.key === 'Tab') return setOpen(false)
    if (!['ArrowDown', 'ArrowUp', 'Home', 'End', 'Enter', ' ', 'Escape'].includes(e.key)) return
    if (e.key === 'Escape') {
      if (open) e.preventDefault()
      return setOpen(false)
    }
    e.preventDefault()
    if (!open) return show()
    if (e.key === 'Enter' || e.key === ' ') choose(active)
    else if (e.key === 'Home') setActive(0)
    else if (e.key === 'End') setActive(options.length - 1)
    else setActive((a) => Math.min(options.length - 1, Math.max(0, a + (e.key === 'ArrowDown' ? 1 : -1))))
  }

  return (
    <div className={cn('flex flex-col gap-1.5', className)}>
      {showLabel && <Label htmlFor={`${id}-box`}>{label}</Label>}
      <div className="relative">
        <button ref={button} id={`${id}-box`} type="button" role="combobox" aria-label={showLabel ? undefined : label} aria-haspopup="listbox" aria-expanded={open} aria-controls={`${id}-list`}
          aria-activedescendant={open ? `${id}-${active}` : undefined}
          onClick={() => {
            button.current?.focus() // Safari does not focus a clicked button, and the list closes when focus leaves.
            if (open) setOpen(false)
            else show()
          }}
          onKeyDown={onKeyDown} onBlur={() => setOpen(false)}
          className={cn(box, 'flex items-center justify-between gap-2 text-left', open && 'border-primary ring-3 ring-primary/25')}>
          {clock(value)}<ChevronDown aria-hidden className="size-4 shrink-0 text-muted" />
        </button>
        {open && (
          <ul ref={list} id={`${id}-list`} role="listbox" aria-label={label} style={{ maxHeight: heightOf(place.rows) }}
            className={cn('absolute left-0 z-20 w-full min-w-32 overflow-y-auto overscroll-contain rounded-[var(--radius-control)] border border-border bg-surface p-1 shadow-lg', place.up ? 'bottom-full mb-1.5' : 'top-full mt-1.5')}>
            {options.map((o, i) => (
              <li key={o} id={`${id}-${i}`} role="option" aria-selected={o === value} style={{ height: rowHeight }}
                onMouseDown={(e) => e.preventDefault()} onClick={() => choose(i)}
                className={cn('flex cursor-pointer items-center justify-between rounded-[10px] px-3 text-[15px] tabular-nums hover:bg-neutral-tint',
                  i === active && 'bg-neutral-tint', o === value ? 'font-semibold text-primary-dark' : 'text-ink')}>
                {clock(o)}{o === value && <Check aria-hidden className="size-4" />}
              </li>
            ))}
          </ul>
        )}
      </div>
    </div>
  )
}
