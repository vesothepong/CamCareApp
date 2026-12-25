import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Copy, Plus, X } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { Spinner } from '@/components/ui/spinner'
import { ApiError } from '@/lib/api'
import { dayProblem, maxBlocksPerDay, setupApi, weekdays, type HoursBlock, type Schedule, type Weekday } from '@/lib/setup'
import { cn } from '@/lib/utils'
import { scheduleKey, useSchedule } from './hooks'

type Week = Record<Weekday, { start: string; end: string }[]>

const short = (time: string) => time.slice(0, 5)

/** "00:00", "00:30" … "23:30": customers book on the half hour, so the hours are set on it too. */
const halfHours = Array.from({ length: 48 }, (_, i) => `${String(Math.floor(i / 2)).padStart(2, '0')}:${i % 2 ? '30' : '00'}`)

/** The next block of a day: from the latest end so far, two hours long, or null when the day is nearly over. */
export function nextBlock(blocks: { start: string; end: string }[]) {
  const start = blocks.map((b) => b.end).sort().at(-1) ?? '08:00'
  if (start > '23:00') return null
  const end = `${String(Number(start.slice(0, 2)) + 2).padStart(2, '0')}${start.slice(2)}`
  return { start, end: end > '23:30' ? '23:30' : end }
}

export function toWeek(blocks: HoursBlock[]): Week {
  const week = Object.fromEntries(weekdays.map((d) => [d, [] as { start: string; end: string }[]])) as Week
  for (const b of blocks) week[b.weekday]?.push({ start: short(b.start), end: short(b.end) })
  for (const d of weekdays) week[d].sort((a, b) => a.start.localeCompare(b.start))
  return week
}

export function toBlocks(week: Week): HoursBlock[] {
  return weekdays.flatMap((weekday) => week[weekday].map((b) => ({ weekday, start: `${b.start}:00`, end: `${b.end}:00` })))
}

export function HoursTab() {
  const schedule = useSchedule()
  if (schedule.isPending) return <Skeleton className="h-96 rounded-[var(--radius-card)]" />
  if (schedule.isError) return <Card><ErrorState message={schedule.error.message} onRetry={() => void schedule.refetch()} /></Card>
  return <HoursEditor schedule={schedule.data} />
}

function HoursEditor({ schedule }: { schedule: Schedule }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const [week, setWeek] = useState<Week>(() => toWeek(schedule.workingHours))
  const [saved, setSaved] = useState(false)
  const problems = Object.fromEntries(weekdays.map((d) => [d, dayProblem(week[d])])) as Record<Weekday, ReturnType<typeof dayProblem>>
  const valid = weekdays.every((d) => !problems[d])

  const save = useMutation({
    mutationFn: () => setupApi.setHours(toBlocks(week)),
    onSuccess: (updated) => { queryClient.setQueryData(scheduleKey, updated); setSaved(true) },
  })

  function change(day: Weekday, blocks: { start: string; end: string }[]) {
    setSaved(false)
    setWeek((w) => ({ ...w, [day]: blocks }))
  }

  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <p className="max-w-2xl text-[15px] text-muted">{t('setup.hours.intro')}</p>
        <Button variant="secondary" onClick={() => {
          setSaved(false)
          setWeek((w) => ({ ...w, ...Object.fromEntries(['tuesday', 'wednesday', 'thursday', 'friday'].map((d) => [d, w.monday.map((b) => ({ ...b }))])) }))
        }}>
          <Copy />{t('setup.hours.copy')}
        </Button>
      </div>
      <Card className="divide-y divide-border/70">
        {weekdays.map((day) => {
          const blocks = week[day]
          const open = blocks.length > 0
          const problem = problems[day]
          const next = nextBlock(blocks)
          return (
            <fieldset key={day} className="flex min-w-0 flex-col gap-3 p-4 sm:flex-row sm:items-start">
              <legend className="sr-only">{t(`setup.hours.days.${day}`)}</legend>
              <div className="flex items-center justify-between gap-3 sm:w-56 sm:shrink-0 sm:pt-0.5">
                <span aria-hidden className="text-[15px] font-semibold text-ink">{t(`setup.hours.days.${day}`)}</span>
                <label className="flex min-h-11 cursor-pointer items-center gap-2 text-[14px] text-muted">
                  <input type="checkbox" className="peer sr-only" checked={open}
                    onChange={(e) => change(day, e.target.checked ? [{ start: '08:00', end: '17:00' }] : [])} />
                  <span aria-hidden className={cn('relative h-6 w-11 rounded-full transition-colors peer-focus-visible:ring-3 peer-focus-visible:ring-primary/30', open ? 'bg-primary' : 'bg-border')}>
                    <span className={cn('absolute top-0.5 size-5 rounded-full bg-white shadow transition-transform', open ? 'translate-x-5.5' : 'translate-x-0.5')} />
                  </span>
                  {/* A fixed width keeps the switches of all days in one line. */}
                  <span className="min-w-14">{open ? t('setup.hours.open') : t('setup.hours.closed')}</span>
                </label>
              </div>
              {open && (
                <div className="flex flex-1 flex-col gap-2">
                  {blocks.map((block, i) => (
                    <div key={i} className="flex items-center gap-2">
                      <TimeSelect label={`${t(`setup.hours.days.${day}`)} ${t('setup.hours.from')}`} value={block.start}
                        onChange={(v) => change(day, blocks.map((b, j) => (j === i ? { ...b, start: v } : b)))} />
                      <span aria-hidden className="text-muted">–</span>
                      <TimeSelect label={`${t(`setup.hours.days.${day}`)} ${t('setup.hours.to')}`} value={block.end} after={block.start}
                        onChange={(v) => change(day, blocks.map((b, j) => (j === i ? { ...b, end: v } : b)))} />
                      <Button variant="ghost" size="icon" className="shrink-0" aria-label={t('setup.hours.removeBlock')} onClick={() => change(day, blocks.filter((_, j) => j !== i))}>
                        <X />
                      </Button>
                    </div>
                  ))}
                  {blocks.length < maxBlocksPerDay && next && (
                    <Button variant="link" className="self-start" onClick={() => change(day, [...blocks, next])}>
                      <Plus />{t('setup.hours.addBlock')}
                    </Button>
                  )}
                  {problem && <p role="alert" className="text-[13px] font-medium text-danger">{t(`setup.hours.problems.${problem}`)}</p>}
                </div>
              )}
            </fieldset>
          )
        })}
      </Card>
      <SaveBar saved={saved} pending={save.isPending} error={save.error} invalid={!valid ? t('setup.hours.fix') : null} onSave={() => save.mutate()} />
    </div>
  )
}

/** A list of half hours, 24-hour like everywhere in CamCare. An end only offers times after its start. */
function TimeSelect({ label, value, after, onChange }: { label: string; value: string; after?: string; onChange: (v: string) => void }) {
  // The current value always stays in the list, even when a later start has just made it wrong: the day then says so.
  const times = halfHours.filter((x) => x === value || !after || x > after)
  const options = times.includes(value) ? times : [...times, value].sort()
  return (
    <select aria-label={label} value={value} onChange={(e) => onChange(e.target.value)}
      className="min-h-12 w-full min-w-0 max-w-32 flex-1 rounded-[var(--radius-field)] border-[1.5px] border-border bg-surface px-3 text-[15px] text-ink tabular-nums focus-visible:border-primary focus-visible:outline-none focus-visible:ring-3 focus-visible:ring-primary/25">
      {options.map((x) => <option key={x} value={x}>{x}</option>)}
    </select>
  )
}

/** The bottom of a settings form: one Save button, what went wrong, or that it worked. */
export function SaveBar({ saved, pending, error, invalid, onSave }: { saved: boolean; pending: boolean; error: unknown; invalid: string | null; onSave: () => void }) {
  const { t } = useTranslation()
  return (
    <div className="flex flex-col items-stretch gap-2 sm:flex-row sm:items-center sm:justify-end">
      {invalid && <p role="alert" className="text-[14px] font-medium text-danger sm:mr-auto">{invalid}</p>}
      {!invalid && error instanceof ApiError && <p role="alert" className="text-[14px] font-medium text-danger sm:mr-auto">{error.message}</p>}
      {saved && !pending && <p role="status" className="text-[14px] font-medium text-success sm:mr-auto">{t('setup.saved')}</p>}
      <Button className="sm:min-w-40" disabled={pending || !!invalid} onClick={onSave}>{pending ? <Spinner /> : t('setup.save')}</Button>
    </div>
  )
}
