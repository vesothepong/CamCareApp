import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { ChoiceCard } from '@/components/ui/choice'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { phnomPenhDistricts, setupApi, type Schedule } from '@/lib/setup'
import { SaveBar } from './HoursTab'
import { scheduleKey, useSchedule } from './hooks'

export function AreasTab() {
  const schedule = useSchedule()
  if (schedule.isPending) return <Skeleton className="h-96 rounded-[var(--radius-card)]" />
  if (schedule.isError) return <Card><ErrorState message={schedule.error.message} onRetry={() => void schedule.refetch()} /></Card>
  return <AreasEditor schedule={schedule.data} />
}

function AreasEditor({ schedule }: { schedule: Schedule }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const [chosen, setChosen] = useState<string[]>(schedule.districts)
  const [saved, setSaved] = useState(false)
  // Districts saved earlier with another spelling stay visible, so nothing disappears silently.
  const all = [...phnomPenhDistricts, ...schedule.districts.filter((d) => !phnomPenhDistricts.includes(d))]

  const save = useMutation({
    mutationFn: () => setupApi.setDistricts(chosen),
    onSuccess: (updated) => { queryClient.setQueryData(scheduleKey, updated); setSaved(true) },
  })
  const pick = (next: string[]) => { setSaved(false); setChosen(next) }

  return (
    <div className="flex flex-col gap-4">
      <p className="max-w-2xl text-[15px] text-muted">{t('setup.areas.intro')}</p>
      <Card className="p-4 sm:p-5">
        <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
          <p className="text-[14px] font-medium text-ink" aria-live="polite">{t('setup.areas.count', { n: chosen.length, total: all.length })}</p>
          <div className="flex gap-1">
            <Button size="sm" variant="ghost" className="min-h-11" onClick={() => pick(all)}>{t('setup.areas.all')}</Button>
            <Button size="sm" variant="ghost" className="min-h-11" onClick={() => pick([])}>{t('setup.areas.none')}</Button>
          </div>
        </div>
        <fieldset className="min-w-0">
          <legend className="sr-only">{t('setup.tabs.areas')}</legend>
          <div className="grid gap-2 sm:grid-cols-2 lg:grid-cols-3">
            {all.map((district) => (
              <ChoiceCard key={district} type="checkbox" name="districts" title={district} checked={chosen.includes(district)}
                onChange={(on) => pick(on ? [...chosen, district] : chosen.filter((d) => d !== district))} />
            ))}
          </div>
        </fieldset>
      </Card>
      <SaveBar saved={saved} pending={save.isPending} error={save.error} invalid={chosen.length === 0 ? t('setup.areas.atLeastOne') : null} onSave={() => save.mutate()} />
    </div>
  )
}
