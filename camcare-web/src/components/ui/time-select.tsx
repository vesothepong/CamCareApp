import { Check, ChevronDown } from 'lucide-react'
import { useId, useLayoutEffect, useRef, useState } from 'react'
import { cn } from '@/lib/utils'

const box = 'min-h-12 w-full rounded-[var(--radius-field)] border-[1.5px] border-border bg-surface px-3 text-[15px] text-ink tabular-nums focus-visible:border-primary focus-visible:outline-none focus-visible:ring-3 focus-visible:ring-primary/25'
const rowHeight = 40
const listHeight = rowHeight * 5 + 8

/** Phones and tablets have their own time list, small and made for a thumb. */
const touch = () => typeof window.matchMedia === 'function' && window.matchMedia('(pointer: coarse)').matches

/** What typed digits mean: "20" is 20:00, "8" is 08:00, "830" is 08:30. -1 when no time in the list fits. */
export function typedTime(options: string[], digits: string) {
  const find = (start: string) => options.findIndex((o) => o.replace(':', '').startsWith(start))
  const exact = find(digits)
  return exact >= 0 ? exact : find(`0${digits}`)
}

/**
 * Picks a time from a short list under the box: five rows show and the rest scroll inside it. (A plain select opens as
 * tall as the screen on a computer.) It opens at the current time, and typing jumps to a time.
 */
export function TimeSelect({ label, value, options, onChange, className }: {
  label: string; value: string; options: string[]; onChange: (value: string) => void; className?: string
}) {
  const id = useId()
  const [native] = useState(touch)
  const [open, setOpen] = useState(false)
  const [up, setUp] = useState(false)
  const [active, setActive] = useState(0)
  const button = useRef<HTMLButtonElement>(null)
  const list = useRef<HTMLUListElement>(null)
  const typed = useRef({ digits: '', at: 0 })

  // Keeps the marked time in the middle of the list, without moving the page.
  useLayoutEffect(() => {
    if (open && list.current) list.current.scrollTop = (active - 2) * rowHeight
  }, [open, active])

  if (native) {
    return (
      <div className={className}>
        <select aria-label={label} value={value} onChange={(e) => onChange(e.target.value)} className={box}>
          {options.map((o) => <option key={o} value={o}>{o}</option>)}
        </select>
      </div>
    )
  }

  function show(at = options.indexOf(value)) {
    const rect = button.current?.getBoundingClientRect()
    setUp(!!rect && rect.bottom + listHeight + 12 > window.innerHeight && rect.top > listHeight)
    setActive(Math.max(0, at))
    setOpen(true)
  }

  function choose(index: number) {
    setOpen(false)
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
    <div className={cn('relative', className)}>
      <button ref={button} type="button" role="combobox" aria-label={label} aria-haspopup="listbox" aria-expanded={open} aria-controls={`${id}-list`}
        aria-activedescendant={open ? `${id}-${active}` : undefined}
        onClick={() => {
          button.current?.focus() // Safari does not focus a clicked button, and the list closes when focus leaves.
          if (open) setOpen(false)
          else show()
        }}
        onKeyDown={onKeyDown} onBlur={() => setOpen(false)}
        className={cn(box, 'flex items-center justify-between gap-2 text-left', open && 'border-primary ring-3 ring-primary/25')}>
        {value}<ChevronDown aria-hidden className="size-4 shrink-0 text-muted" />
      </button>
      {open && (
        <ul ref={list} id={`${id}-list`} role="listbox" aria-label={label} style={{ maxHeight: listHeight }}
          className={cn('absolute left-0 z-20 w-full min-w-32 overflow-y-auto overscroll-contain rounded-[var(--radius-control)] border border-border bg-surface p-1 shadow-lg', up ? 'bottom-full mb-1.5' : 'top-full mt-1.5')}>
          {options.map((o, i) => (
            <li key={o} id={`${id}-${i}`} role="option" aria-selected={o === value} style={{ height: rowHeight }}
              onMouseDown={(e) => e.preventDefault()} onClick={() => choose(i)}
              className={cn('flex cursor-pointer items-center justify-between rounded-[10px] px-3 text-[15px] tabular-nums hover:bg-neutral-tint',
                i === active && 'bg-neutral-tint', o === value ? 'font-semibold text-primary-dark' : 'text-ink')}>
              {o}{o === value && <Check aria-hidden className="size-4" />}
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}
