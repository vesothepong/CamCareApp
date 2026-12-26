import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Eye, EyeOff, Pencil, Plus, Wrench } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { ChoiceCard } from '@/components/ui/choice'
import { Dialog } from '@/components/ui/dialog'
import { Field } from '@/components/ui/field'
import { Label } from '@/components/ui/label'
import { EmptyState, ErrorState, Skeleton } from '@/components/ui/states'
import { Spinner } from '@/components/ui/spinner'
import { StatusPill } from '@/components/ui/status-pill'
import { TextareaField } from '@/components/ui/textarea'
import { ApiError } from '@/lib/api'
import { money, type Language } from '@/lib/format'
import { providerApi, type Category } from '@/lib/provider'
import { durationOptions, durationText, maxServices, setupApi, type Service, type ServiceBody } from '@/lib/setup'
import { useMyApplication } from '../application/useMyApplication'
import { cn } from '@/lib/utils'
import { scheduleKey, servicesKey, useSchedule, useServices } from './hooks'

const selectClass = 'min-h-12 w-full rounded-[var(--radius-field)] border-[1.5px] border-border bg-surface px-3 text-[15px] text-ink focus-visible:border-primary focus-visible:outline-none focus-visible:ring-3 focus-visible:ring-primary/25 disabled:bg-neutral-tint'

/** The provider's services: what customers can book, at what price. */
export function ServicesTab() {
  const { t, i18n } = useTranslation()
  const services = useServices()
  const application = useMyApplication()
  const categories = useQuery({ queryKey: ['categories', i18n.language], queryFn: () => providerApi.categories(i18n.language) })
  const [editing, setEditing] = useState<Service | 'new' | null>(null)

  // Only the categories this provider was approved for.
  const allowed = (categories.data ?? []).filter((c) => application.data?.categoryIds.includes(c.id))
  const count = services.data?.length ?? 0

  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <p className="max-w-2xl text-[15px] text-muted">{t('setup.services.intro')}</p>
        <Button onClick={() => setEditing('new')} disabled={!services.data || count >= maxServices || allowed.length === 0}>
          <Plus />{t('setup.services.add')}
        </Button>
      </div>
      {services.data?.some((s) => s.bookingType === 'fixed_price') && <InstantBooking />}
      {count >= maxServices && <p className="text-[13px] text-muted">{t('setup.services.limit', { n: maxServices })}</p>}

      {services.isPending ? (
        <div className="grid gap-3 md:grid-cols-2">{[0, 1].map((i) => <Skeleton key={i} className="h-36 rounded-[var(--radius-card)]" />)}</div>
      ) : services.isError ? (
        <Card><ErrorState message={services.error.message} onRetry={() => void services.refetch()} /></Card>
      ) : count === 0 ? (
        <Card>
          <EmptyState icon={Wrench} title={t('setup.services.empty')} body={t('setup.services.emptyBody')}>
            <Button className="mt-3" onClick={() => setEditing('new')} disabled={allowed.length === 0}><Plus />{t('setup.services.add')}</Button>
          </EmptyState>
        </Card>
      ) : (
        <ul className="grid gap-3 md:grid-cols-2">
          {services.data.map((s) => (
            <li key={s.id}><ServiceCard service={s} category={categories.data?.find((c) => c.id === s.categoryId)} onEdit={() => setEditing(s)} /></li>
          ))}
        </ul>
      )}

      {editing && (
        <ServiceDialog service={editing === 'new' ? null : editing} categories={allowed} allCategories={categories.data ?? []} onClose={() => setEditing(null)} />
      )}
    </div>
  )
}

/** The switch for booking by paying. It saves at once, like the switches on a phone. */
function InstantBooking() {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const schedule = useSchedule()
  const save = useMutation({
    mutationFn: setupApi.setInstantBooking,
    onSuccess: (updated) => queryClient.setQueryData(scheduleKey, updated),
  })
  if (!schedule.data) return null
  const on = save.isPending ? save.variables : schedule.data.instantBooking
  return (
    <Card className="p-4 sm:p-5">
      <div className="flex items-start justify-between gap-4">
        <div>
          <h2 id="instant-title" className="text-[16px] font-semibold text-ink">{t('setup.instant.title')}</h2>
          <p id="instant-text" className="mt-1 max-w-xl text-[14px] text-ink">{t(on ? 'setup.instant.on' : 'setup.instant.off')}</p>
          <p className="mt-1 max-w-xl text-[13px] text-muted">{t('setup.instant.note')}</p>
        </div>
        <label className="grid min-h-11 min-w-11 cursor-pointer place-items-center">
          <input type="checkbox" role="switch" className="peer sr-only" checked={on} disabled={save.isPending}
            aria-labelledby="instant-title" aria-describedby="instant-text" onChange={(e) => save.mutate(e.target.checked)} />
          <span aria-hidden className={cn('relative h-6 w-11 rounded-full transition-colors peer-focus-visible:ring-3 peer-focus-visible:ring-primary/30', on ? 'bg-primary' : 'bg-border')}>
            <span className={cn('absolute left-0 top-0.5 size-5 rounded-full bg-white shadow transition-transform', on ? 'translate-x-5.5' : 'translate-x-0.5')} />
          </span>
        </label>
      </div>
      {save.error && <p role="alert" className="mt-2 text-[13px] font-medium text-danger">{save.error.message}</p>}
    </Card>
  )
}

function ServiceCard({ service, category, onEdit }: { service: Service; category?: Category; onEdit: () => void }) {
  const { t, i18n } = useTranslation()
  const language = (i18n.language === 'km' ? 'km' : 'en') as Language
  const queryClient = useQueryClient()
  const toggle = useMutation({
    mutationFn: () => setupApi.setActive(service.id, !service.isActive),
    onSuccess: (updated) => queryClient.setQueryData<Service[]>(servicesKey, (all) => all?.map((s) => (s.id === updated.id ? updated : s))),
  })
  const words = { h: t('setup.h'), min: t('setup.min') }
  const title = language === 'km' && service.titleKm ? service.titleKm : service.titleEn
  const detail = service.bookingType === 'fixed_price'
    ? t('setup.services.from', { price: money(service.basePrice ?? 0, service.currency, language), duration: durationText(service.durationMinutes ?? 0, words) })
    : service.durationMinutes ? t('setup.services.quoteDuration', { duration: durationText(service.durationMinutes, words) }) : ''

  return (
    <Card className={`flex h-full flex-col gap-3 p-4 ${service.isActive ? '' : 'bg-page'}`}>
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <h3 className="text-[16px] font-semibold text-ink">{title}</h3>
          <p className="text-[13px] text-muted">{category?.name}</p>
        </div>
        <StatusPill kind={service.isActive ? 'done' : 'ended'}>{service.isActive ? t('setup.services.active') : t('setup.services.inactive')}</StatusPill>
      </div>
      <div className="text-[14px] text-ink">
        <p className="font-medium">{service.bookingType === 'fixed_price' ? t('setup.services.fixed') : t('setup.services.quote')}</p>
        {detail && <p className="text-muted">{detail}</p>}
      </div>
      {toggle.error instanceof ApiError && <p role="alert" className="text-[13px] font-medium text-danger">{toggle.error.message}</p>}
      <div className="mt-auto flex flex-wrap gap-2">
        <Button size="sm" variant="secondary" className="min-h-11" onClick={onEdit} aria-label={`${t('setup.services.edit')}: ${title}`}><Pencil />{t('setup.services.edit')}</Button>
        <Button size="sm" variant="ghost" className="min-h-11" disabled={toggle.isPending} onClick={() => toggle.mutate()}>
          {toggle.isPending ? <Spinner /> : service.isActive ? <><EyeOff />{t('setup.services.hide')}</> : <><Eye />{t('setup.services.show')}</>}
        </Button>
      </div>
    </Card>
  )
}

function ServiceDialog({ service, categories, allCategories, onClose }: { service: Service | null; categories: Category[]; allCategories: Category[]; onClose: () => void }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const first = categories[0]
  const [form, setForm] = useState<ServiceBody>(() =>
    service
      ? { categoryId: service.categoryId, titleEn: service.titleEn, titleKm: service.titleKm, description: service.description, bookingType: service.bookingType, basePrice: service.basePrice, currency: service.currency, durationMinutes: service.durationMinutes }
      : { categoryId: first?.id ?? '', titleEn: '', titleKm: null, description: null, bookingType: first?.defaultBookingType ?? 'fixed_price', basePrice: null, currency: 'USD', durationMinutes: 120 },
  )
  const [price, setPrice] = useState(service?.basePrice != null ? String(service.basePrice) : '')
  const [tried, setTried] = useState(false)
  const fixed = form.bookingType === 'fixed_price'

  const errors = {
    category: form.categoryId ? null : t('setup.services.errors.category'),
    title: form.titleEn.trim() ? null : t('setup.services.errors.title'),
    price: !fixed || (Number(price) > 0 && /^\d+(\.\d{1,2})?$/.test(price.trim())) ? null : t('setup.services.errors.price'),
    duration: !fixed || form.durationMinutes ? null : t('setup.services.errors.duration'),
  }
  const valid = Object.values(errors).every((e) => !e)

  const save = useMutation({
    mutationFn: () => {
      const body: ServiceBody = {
        ...form,
        titleEn: form.titleEn.trim(),
        titleKm: form.titleKm?.trim() || null,
        description: form.description?.trim() || null,
        basePrice: fixed ? Number(price) : price.trim() ? Number(price) : null,
      }
      return service ? setupApi.updateService(service.id, body) : setupApi.createService(body)
    },
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: servicesKey })
      onClose()
    },
  })

  const set = (patch: Partial<ServiceBody>) => setForm((f) => ({ ...f, ...patch }))
  const categoryChoices = service ? allCategories.filter((c) => c.id === service.categoryId) : categories

  return (
    <Dialog
      open
      onOpenChange={(open) => { if (!open) onClose() }}
      title={service ? t('setup.services.dialogEdit') : t('setup.services.dialogAdd')}
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>{t('bookings.actions.keep')}</Button>
          <Button disabled={save.isPending} onClick={() => { setTried(true); if (valid) save.mutate() }}>{save.isPending ? <Spinner /> : t('setup.save')}</Button>
        </>
      }
    >
      <div className="flex flex-col gap-4">
        <div className="flex flex-col gap-1.5">
          <Label htmlFor="service-category">{t('setup.services.category')}</Label>
          <select id="service-category" className={selectClass} value={form.categoryId} disabled={!!service}
            onChange={(e) => {
              const category = categories.find((c) => c.id === e.target.value)
              set({ categoryId: e.target.value, bookingType: category?.defaultBookingType ?? form.bookingType })
            }}>
            {categoryChoices.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
          </select>
          {service && <p className="text-[13px] text-muted">{t('setup.services.categoryFixed')}</p>}
        </div>
        <Field label={t('setup.services.titleEn')} hint={t('setup.services.titleEnHint')} maxLength={150} value={form.titleEn}
          onChange={(e) => set({ titleEn: e.target.value })} error={tried ? errors.title : null} />
        <Field label={t('setup.services.titleKm')} lang="km" maxLength={150} value={form.titleKm ?? ''} onChange={(e) => set({ titleKm: e.target.value })} />
        <TextareaField label={t('setup.services.description')} maxLength={2000} count value={form.description ?? ''} onChange={(e) => set({ description: e.target.value })} />

        <fieldset className="flex min-w-0 flex-col gap-2">
          <legend className="mb-1.5 text-[13px] font-medium text-ink">{t('setup.services.bookingType')}</legend>
          <ChoiceCard type="radio" name="booking-type" checked={fixed} onChange={() => set({ bookingType: 'fixed_price', durationMinutes: form.durationMinutes ?? 120 })}
            title={t('setup.services.fixed')} description={t('setup.services.fixedHint')} />
          <ChoiceCard type="radio" name="booking-type" checked={!fixed} onChange={() => set({ bookingType: 'quote_based' })}
            title={t('setup.services.quote')} description={t('setup.services.quoteHint')} />
        </fieldset>

        {fixed && (
          <div className="grid grid-cols-[1fr_7rem] gap-3">
            <Field label={t('setup.services.price')} inputMode="decimal" placeholder="0.00" value={price} onChange={(e) => setPrice(e.target.value)} error={tried ? errors.price : null} />
            <div className="flex flex-col gap-1.5">
              <Label htmlFor="service-currency">{t('setup.services.currency')}</Label>
              <select id="service-currency" className={selectClass} value={form.currency} onChange={(e) => set({ currency: e.target.value as 'USD' | 'KHR' })}>
                <option value="USD">USD $</option>
                <option value="KHR">KHR ៛</option>
              </select>
            </div>
          </div>
        )}

        <div className="flex flex-col gap-1.5">
          <Label htmlFor="service-duration">{fixed ? t('setup.services.duration') : t('setup.services.durationQuote')}</Label>
          <select id="service-duration" className={selectClass} value={form.durationMinutes ?? ''}
            onChange={(e) => set({ durationMinutes: e.target.value ? Number(e.target.value) : null })}>
            {!fixed && <option value="">—</option>}
            {durationOptions.map((m) => <option key={m} value={m}>{durationText(m, { h: t('setup.h'), min: t('setup.min') })}</option>)}
          </select>
          {tried && errors.duration && <p role="alert" className="text-[13px] font-medium text-danger">{errors.duration}</p>}
        </div>

        {save.error instanceof ApiError && <p role="alert" className="rounded-[var(--radius-field)] bg-danger-tint px-3.5 py-2.5 text-[14px] font-medium text-danger">{save.error.message}</p>}
      </div>
    </Dialog>
  )
}
