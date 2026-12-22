import { useTranslation } from 'react-i18next'
import { useSearchParams } from 'react-router'
import { PageHeader } from '@/components/layout/PageHeader'
import { cn } from '@/lib/utils'
import { HoursTab } from './HoursTab'
import { ServicesTab } from './ServicesTab'
import { TimeOffTab } from './TimeOffTab'
import { WorkAreaTab } from './WorkAreaTab'

const tabs = ['services', 'hours', 'areas', 'timeOff'] as const
type Tab = (typeof tabs)[number]

/** /provider/services: services, working hours, where they work and days off, one tab each (the tab is in the address). */
export function SetupPage() {
  const { t } = useTranslation()
  const [params, setParams] = useSearchParams()
  const tab: Tab = (tabs as readonly string[]).includes(params.get('tab') ?? '') ? (params.get('tab') as Tab) : 'services'

  return (
    <>
      <PageHeader title={t('setup.title')} />
      <div role="tablist" aria-label={t('setup.title')} className="mb-5 flex gap-1 overflow-x-auto rounded-[var(--radius-control)] bg-neutral-tint p-1">
        {tabs.map((key) => (
          <button key={key} role="tab" type="button" id={`setup-tab-${key}`} aria-selected={tab === key} aria-controls="setup-panel"
            onClick={() => setParams(key === 'services' ? {} : { tab: key }, { replace: true })}
            className={cn('min-h-10 flex-1 whitespace-nowrap rounded-[10px] px-3 text-[14px] font-medium transition-colors',
              tab === key ? 'bg-surface text-primary-dark shadow-sm' : 'text-muted hover:text-ink')}>
            {t(`setup.tabs.${key}`)}
          </button>
        ))}
      </div>
      <div id="setup-panel" role="tabpanel" aria-labelledby={`setup-tab-${tab}`}>
        {tab === 'services' && <ServicesTab />}
        {tab === 'hours' && <HoursTab />}
        {tab === 'areas' && <WorkAreaTab />}
        {tab === 'timeOff' && <TimeOffTab />}
      </div>
    </>
  )
}
