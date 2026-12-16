import { ChevronLeft, ChevronRight, Search, X } from 'lucide-react'
import { useEffect, useId, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useSearchParams } from 'react-router'
import { Button } from '@/components/ui/button'
import type { ListFilter } from '@/lib/admin'
import { cn } from '@/lib/utils'

/** The list's search, filters and page live in the address, so a filtered list can be shared or reloaded. */
export function useListFilter(): [ListFilter, (next: Partial<ListFilter>) => void] {
  const [params, setParams] = useSearchParams()
  const filter: ListFilter = {
    q: params.get('q') ?? '',
    status: params.get('status') ?? '',
    role: params.get('role') ?? '',
    page: Math.max(1, Number(params.get('page')) || 1),
  }
  const update = (next: Partial<ListFilter>) => {
    const merged = { ...filter, ...next, page: next.page ?? 1 }
    const out: Record<string, string> = {}
    if (merged.q) out.q = merged.q
    if (merged.status) out.status = merged.status
    if (merged.role) out.role = merged.role
    if (merged.page && merged.page > 1) out.page = String(merged.page)
    setParams(out, { replace: true })
  }
  return [filter, update]
}

/** Search as you type, sent after a short pause. */
export function SearchBox({ value, label, onSearch }: { value: string; label: string; onSearch: (q: string) => void }) {
  const { t } = useTranslation()
  const id = useId()
  const [text, setText] = useState(value)
  // When the address changes the search (back button, a link), show it: adjusting state while rendering, as React suggests.
  const [seen, setSeen] = useState(value)
  if (seen !== value) {
    setSeen(value)
    setText(value)
  }
  useEffect(() => {
    if (text.trim() === value) return
    const timer = setTimeout(() => onSearch(text.trim()), 350)
    return () => clearTimeout(timer)
  }, [text, value, onSearch])
  return (
    <div className="relative min-w-0 flex-1 basis-64">
      <label htmlFor={id} className="sr-only">{label}</label>
      <Search aria-hidden className="pointer-events-none absolute left-3.5 top-1/2 size-4.5 -translate-y-1/2 text-muted" />
      <input id={id} type="search" value={text} placeholder={label} maxLength={100} onChange={(e) => setText(e.target.value)}
        className="h-12 w-full rounded-[var(--radius-field)] border-[1.5px] border-border bg-surface pl-10 pr-11 text-[15px] text-ink placeholder:text-muted focus-visible:border-primary focus-visible:outline-none focus-visible:ring-3 focus-visible:ring-primary/25 [&::-webkit-search-cancel-button]:hidden" />
      {text && (
        <button type="button" aria-label={t('console.clearSearch')} onClick={() => { setText(''); onSearch('') }}
          className="absolute right-1 top-1/2 grid size-10 -translate-y-1/2 place-items-center rounded-full text-muted hover:bg-neutral-tint">
          <X aria-hidden className="size-4" />
        </button>
      )}
    </div>
  )
}

export function FilterSelect({ label, value, options, onChange, className }: {
  label: string; value: string; options: { value: string; label: string }[]; onChange: (v: string) => void; className?: string
}) {
  const id = useId()
  return (
    <div className={cn('min-w-0', className)}>
      <label htmlFor={id} className="sr-only">{label}</label>
      <select id={id} value={value} onChange={(e) => onChange(e.target.value)}
        className="h-12 w-full rounded-[var(--radius-field)] border-[1.5px] border-border bg-surface px-3.5 text-[15px] text-ink focus-visible:border-primary focus-visible:outline-none focus-visible:ring-3 focus-visible:ring-primary/25">
        {options.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
      </select>
    </div>
  )
}

/** "1–25 of 80" with previous and next. */
export function Pager({ page, pageSize, total, onPage }: { page: number; pageSize: number; total: number; onPage: (p: number) => void }) {
  const { t } = useTranslation()
  if (total === 0) return null
  const from = (page - 1) * pageSize + 1
  const to = Math.min(total, page * pageSize)
  return (
    <nav aria-label={t('console.pages')} className="flex items-center justify-between gap-3 border-t border-border/60 px-4 py-2.5 sm:px-5">
      <p className="text-[14px] text-muted" aria-live="polite">{t('console.range', { from, to, total })}</p>
      <div className="flex gap-1">
        <Button variant="ghost" size="icon" aria-label={t('console.previous')} disabled={page <= 1} className="disabled:bg-transparent disabled:opacity-35" onClick={() => onPage(page - 1)}><ChevronLeft /></Button>
        <Button variant="ghost" size="icon" aria-label={t('console.next')} disabled={to >= total} className="disabled:bg-transparent disabled:opacity-35" onClick={() => onPage(page + 1)}><ChevronRight /></Button>
      </div>
    </nav>
  )
}
