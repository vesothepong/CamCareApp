import { useMutation, useQueryClient } from '@tanstack/react-query'
import { LocateFixed } from 'lucide-react'
import { lazy, Suspense, useId, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Spinner } from '@/components/ui/spinner'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { defaultRadiusKm, inPhnomPenh, maxRadiusKm, minRadiusKm, setupApi, type Place, type Schedule } from '@/lib/setup'
import { SaveBar } from './HoursTab'
import { scheduleKey, useSchedule } from './hooks'

// The map library loads only when this tab is opened.
const WorkAreaMap = lazy(() => import('./WorkAreaMap'))

export function WorkAreaTab() {
  const schedule = useSchedule()
  if (schedule.isPending) return <Skeleton className="h-96 rounded-[var(--radius-card)]" />
  if (schedule.isError) return <Card><ErrorState message={schedule.error.message} onRetry={() => void schedule.refetch()} /></Card>
  return <WorkAreaEditor schedule={schedule.data} />
}

function WorkAreaEditor({ schedule }: { schedule: Schedule }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const sliderId = useId()
  const [base, setBase] = useState<Place | null>(schedule.workArea)
  const [radius, setRadius] = useState(schedule.workArea?.radiusKm ?? defaultRadiusKm)
  const [saved, setSaved] = useState(false)
  const [locating, setLocating] = useState(false)
  const [problem, setProblem] = useState<'denied' | 'failed' | 'outside' | null>(null)

  const save = useMutation({
    mutationFn: () => setupApi.setWorkArea(base!, radius),
    onSuccess: (updated) => { queryClient.setQueryData(scheduleKey, updated); setSaved(true) },
  })

  const moveTo = (place: Place) => {
    setSaved(false)
    if (!inPhnomPenh(place)) { setProblem('outside'); return }
    setProblem(null)
    setBase(place)
  }

  const useMyLocation = () => {
    if (!navigator.geolocation) { setProblem('failed'); return }
    setLocating(true)
    navigator.geolocation.getCurrentPosition(
      ({ coords }) => { setLocating(false); moveTo({ latitude: coords.latitude, longitude: coords.longitude }) },
      (error) => { setLocating(false); setProblem(error.code === error.PERMISSION_DENIED ? 'denied' : 'failed') },
      { enableHighAccuracy: true, timeout: 15_000 },
    )
  }

  return (
    <div className="flex flex-col gap-4">
      <p className="max-w-2xl text-[15px] text-muted">{t('setup.areas.intro')}</p>
      {!schedule.workArea && schedule.districts.length > 0 && (
        <p className="rounded-[var(--radius-field)] bg-primary-tint px-4 py-3 text-[14px] text-primary-dark">{t('setup.areas.districtsNow', { districts: schedule.districts.join(', ') })}</p>
      )}
      <Card className="flex flex-col gap-5 p-4 sm:p-5">
        <div className="flex flex-col gap-3">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <p className="text-[14px] font-medium text-ink">{t(base ? 'setup.areas.moveBase' : 'setup.areas.placeBase')}</p>
            <Button size="sm" variant="secondary" className="min-h-11" disabled={locating} onClick={useMyLocation}>
              {locating ? <Spinner /> : <LocateFixed aria-hidden />}{t('setup.areas.myLocation')}
            </Button>
          </div>
          {problem && <p role="alert" className="text-[14px] font-medium text-warning">{t(`setup.areas.problems.${problem}`)}</p>}
          <Suspense fallback={<Skeleton className="h-80 rounded-[var(--radius-control)] sm:h-[420px]" />}>
            <WorkAreaMap base={base} radiusKm={radius} label={t('setup.areas.base')} onMove={moveTo} />
          </Suspense>
          <p className="text-[13px] text-muted">{t('setup.areas.private')}</p>
        </div>
        <div>
          <div className="flex items-baseline justify-between gap-3">
            <label htmlFor={sliderId} className="text-[14px] font-medium text-ink">{t('setup.areas.radius')}</label>
            <output htmlFor={sliderId} className="text-[17px] font-semibold text-ink">{t('setup.areas.km', { n: radius })}</output>
          </div>
          <input id={sliderId} type="range" min={minRadiusKm} max={maxRadiusKm} step={1} value={radius}
            aria-valuetext={t('setup.areas.km', { n: radius })}
            onChange={(e) => { setSaved(false); setRadius(Number(e.target.value)) }}
            className="mt-1 h-11 w-full accent-primary" />
          <p className="text-[13px] text-muted">{t('setup.areas.straightLine')}</p>
        </div>
      </Card>
      <SaveBar saved={saved} pending={save.isPending} error={save.error} invalid={base ? null : t('setup.areas.baseFirst')} onSave={() => save.mutate()} />
    </div>
  )
}
