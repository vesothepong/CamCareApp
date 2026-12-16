import { useMutation, useQueryClient } from '@tanstack/react-query'
import { CalendarOff, Plus, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Field } from '@/components/ui/field'
import { EmptyState, ErrorState, Skeleton } from '@/components/ui/states'
import { Spinner } from '@/components/ui/spinner'
import { ApiError } from '@/lib/api'
import { cambodiaIso } from '@/lib/bookings'
import { apiDate, day, type Language } from '@/lib/format'
import { maxTimeOffDays, setupApi, type Schedule, type TimeOff } from '@/lib/setup'
import { scheduleKey, useSchedule } from './hooks'

/** The day after a "2026-12-18" date, as "2026-12-19" (calendar arithmetic, no time zones involved). */
export function nextDay(date: string) {
  const d = new Date(`${date}T00:00:00Z`)
  d.setUTCDate(d.getUTCDate() + 1)
  return d.toISOString().slice(0, 10)
}

export function daysBetween(from: string, to: string) {
  return Math.round((new Date(`${to}T00:00:00Z`).getTime() - new Date(`${from}T00:00:00Z`).getTime()) / 864e5) + 1
}

/** Whole days off, from the start of the first day to the end of the last, in Cambodia time. */
export function TimeOffTab() {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const schedule = useSchedule()
  const queryClient = useQueryClient()
  const [today] = useState(() => apiDate(new Date()))
  const [from, setFrom] = useState(today)
  const [to, setTo] = useState(today)
  const [reason, setReason] = useState('')

  const problem = to < from ? 'order' : from < today ? 'past' : daysBetween(from, to) > maxTimeOffDays ? 'long' : null
  const add = useMutation({
    mutationFn: () => setupApi.addTimeOff(cambodiaIso(from, '00:00'), cambodiaIso(nextDay(to), '00:00'), reason.trim() || null),
    onSuccess: (added) => {
      queryClient.setQueryData<Schedule>(scheduleKey, (current) => (current ? { ...current, timeOff: [...current.timeOff, added] } : current))
      setReason('')
    },
  })
  const remove = useMutation({
    mutationFn: (id: string) => setupApi.removeTimeOff(id),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: scheduleKey }),
  })

  const label = (item: TimeOff) => {
    const first = day(item.startsAt, language)
    const last = day(new Date(new Date(item.endsAt).getTime() - 1), language)
    return first === last ? t('setup.timeOff.oneDay', { day: first }) : t('setup.timeOff.range', { from: first, to: last })
  }
  const upcoming = (schedule.data?.timeOff ?? []).filter((x) => new Date(x.endsAt) > new Date()).sort((a, b) => a.startsAt.localeCompare(b.startsAt))

  return (
    <div className="flex flex-col gap-4">
      <p className="max-w-2xl text-[15px] text-muted">{t('setup.timeOff.intro')}</p>
      <Card className="p-4 sm:p-5">
        <form className="grid gap-3 sm:grid-cols-[1fr_1fr_2fr_auto] sm:items-end" onSubmit={(e) => { e.preventDefault(); if (!problem) add.mutate() }}>
          <Field label={t('setup.timeOff.from')} type="date" min={today} value={from} onChange={(e) => { setFrom(e.target.value); if (to < e.target.value) setTo(e.target.value) }} />
          <Field label={t('setup.timeOff.to')} type="date" min={from} value={to} onChange={(e) => setTo(e.target.value)} />
          <Field label={t('setup.timeOff.reason')} maxLength={200} value={reason} onChange={(e) => setReason(e.target.value)} />
          <Button type="submit" disabled={add.isPending || !!problem}>{add.isPending ? <Spinner /> : <><Plus />{t('setup.timeOff.add')}</>}</Button>
        </form>
        {problem && <p role="alert" className="mt-2 text-[13px] font-medium text-danger">{t(`setup.timeOff.errors.${problem}`)}</p>}
        {add.error instanceof ApiError && <p role="alert" className="mt-2 text-[13px] font-medium text-danger">{add.error.message}</p>}
      </Card>

      {schedule.isPending ? <Skeleton className="h-24 rounded-[var(--radius-card)]" />
        : schedule.isError ? <Card><ErrorState message={schedule.error.message} onRetry={() => void schedule.refetch()} /></Card>
        : upcoming.length === 0 ? <Card><EmptyState icon={CalendarOff} title={t('setup.timeOff.empty')} /></Card>
        : (
          <Card>
            <ul className="divide-y divide-border/70">
              {upcoming.map((item) => (
                <li key={item.id} className="flex items-center justify-between gap-3 p-4">
                  <div className="min-w-0">
                    <p className="text-[15px] font-medium text-ink">{label(item)}</p>
                    {item.reason && <p className="truncate text-[13px] text-muted">{item.reason}</p>}
                  </div>
                  <Button variant="ghost" size="sm" className="min-h-11 text-danger hover:bg-danger-tint" disabled={remove.isPending}
                    aria-label={t('setup.timeOff.removeLabel', { from: day(item.startsAt, language) })} onClick={() => remove.mutate(item.id)}>
                    <Trash2 />{t('setup.timeOff.remove')}
                  </Button>
                </li>
              ))}
            </ul>
          </Card>
        )}
    </div>
  )
}
