import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { ChoiceCard } from '@/components/ui/choice'
import { Dialog } from '@/components/ui/dialog'
import { Field } from '@/components/ui/field'
import { Spinner } from '@/components/ui/spinner'
import { ApiError } from '@/lib/api'
import { adminApi, adminCategoriesKey, docTypeFallback, knownDocTypes, type AdminCategory, type BookingType, type CategoryBody } from '@/lib/admin'

type Errors = Partial<Record<'nameEn' | 'nameKm' | 'sortOrder' | 'commission' | 'documents' | 'custom', string>>

/** Checks the form the way the backend does, so mistakes show next to the field before anything is sent. */
export function categoryErrors(form: { nameEn: string; nameKm: string; sortOrder: string; commission: string; documents: string[] }, t: (k: string) => string): Errors {
  const errors: Errors = {}
  if (!form.nameEn.trim() || form.nameEn.trim().length > 100) errors.nameEn = t('categories.errors.nameEn')
  if (form.nameKm.trim().length > 100) errors.nameKm = t('categories.errors.nameKm')
  if (!/^-?\d+$/.test(form.sortOrder.trim())) errors.sortOrder = t('categories.errors.sortOrder')
  if (form.commission.trim()) {
    const n = Number(form.commission)
    if (!Number.isFinite(n) || n < 0 || n > 100 || !/^\d+(\.\d{1,2})?$/.test(form.commission.trim())) errors.commission = t('categories.errors.commission')
  }
  if (form.documents.length === 0) errors.documents = t('categories.errors.documents')
  return errors
}

export function CategoryDialog({ category, nextOrder, onClose }: { category: AdminCategory | null; nextOrder: number; onClose: () => void }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const [nameEn, setNameEn] = useState(category?.nameEn ?? '')
  const [nameKm, setNameKm] = useState(category?.nameKm ?? '')
  const [type, setType] = useState<BookingType>(category?.defaultBookingType ?? 'quote_based')
  const [sortOrder, setSortOrder] = useState(String(category?.sortOrder ?? nextOrder))
  const [commission, setCommission] = useState(category?.commissionOverride == null ? '' : String(category.commissionOverride))
  const [documents, setDocuments] = useState<string[]>(category?.requiredDocuments ?? ['national_id'])
  const [custom, setCustom] = useState('')
  const [tried, setTried] = useState(false)
  const [server, setServer] = useState<Errors & { general?: string }>({})

  const options = [...new Set([...knownDocTypes, ...(category?.requiredDocuments ?? []), ...documents])]
  const errors = categoryErrors({ nameEn, nameKm, sortOrder, commission, documents }, t)
  const shown: Errors = tried ? { ...errors, ...server } : server

  const save = useMutation({
    mutationFn: (body: CategoryBody) => (category ? adminApi.updateCategory(category.id, body) : adminApi.createCategory(body)),
    onSuccess: (saved) => {
      queryClient.setQueryData<AdminCategory[]>(adminCategoriesKey, (all) =>
        all ? (category ? all.map((c) => (c.id === saved.id ? saved : c)) : [...all, saved]) : all)
      void queryClient.invalidateQueries({ queryKey: ['categories'] })
      onClose()
    },
    onError: (e) => {
      if (e instanceof ApiError && e.code === 'category.duplicate') setServer({ nameEn: t('categories.errors.duplicate') })
      else setServer({ general: e.message })
    },
  })

  function submit() {
    setTried(true)
    setServer({})
    if (Object.keys(errors).length > 0) return
    save.mutate({
      nameEn: nameEn.trim(),
      nameKm: nameKm.trim() || null,
      iconKey: category?.iconKey ?? null,
      defaultBookingType: type,
      sortOrder: Number(sortOrder),
      commissionOverride: commission.trim() ? Number(commission) : null,
      requiredDocuments: documents,
    })
  }

  function addCustom() {
    const key = custom.trim().toLowerCase().replace(/[^a-z0-9]+/g, '_').replace(/^_|_$/g, '')
    if (!key || key.length > 30) { setServer({ custom: t('categories.errors.custom') }); return }
    setDocuments((d) => (d.includes(key) ? d : [...d, key]))
    setCustom('')
    setServer({})
  }

  return (
    <Dialog open onOpenChange={(o) => !o && onClose()} title={category ? t('categories.editTitle', { name: category.nameEn }) : t('categories.addTitle')}
      footer={<>
        <Button variant="ghost" onClick={onClose}>{t('common.cancel')}</Button>
        <Button disabled={save.isPending} onClick={submit}>{save.isPending && <Spinner />}{t(category ? 'categories.save' : 'categories.create')}</Button>
      </>}>
      <form className="flex flex-col gap-4" noValidate onSubmit={(e) => { e.preventDefault(); submit() }}>
        <Field label={t('categories.nameEn')} value={nameEn} maxLength={100} onChange={(e) => setNameEn(e.target.value)} error={shown.nameEn} autoFocus />
        <Field label={t('categories.nameKm')} hint={t('categories.nameKmHint')} lang="km" value={nameKm} maxLength={100} onChange={(e) => setNameKm(e.target.value)} error={shown.nameKm} />
        <fieldset className="min-w-0">
          <legend className="mb-1.5 text-[14px] font-medium text-ink">{t('categories.type')}</legend>
          <div className="grid gap-2">
            {(['quote_based', 'fixed_price'] as const).map((v) => (
              <ChoiceCard key={v} type="radio" name="booking-type" checked={type === v} onChange={() => setType(v)}
                title={t(`categories.types.${v}`)} description={t(`categories.typeHelp.${v}`)} />
            ))}
          </div>
        </fieldset>
        <div className="grid grid-cols-2 gap-3">
          <Field label={t('categories.feeLabel')} hint={t('categories.feeHint')} inputMode="decimal" value={commission} onChange={(e) => setCommission(e.target.value)} error={shown.commission} />
          <Field label={t('categories.orderLabel')} hint={t('categories.orderHint')} inputMode="numeric" value={sortOrder} onChange={(e) => setSortOrder(e.target.value)} error={shown.sortOrder} />
        </div>
        <fieldset className="min-w-0" aria-describedby={shown.documents ? 'docs-error' : undefined}>
          <legend className="mb-1 text-[14px] font-medium text-ink">{t('categories.documents')}</legend>
          <p className="mb-2 text-[13px] text-muted">{t('categories.documentsHint')}</p>
          <div className="grid gap-2">
            {options.map((d) => (
              <ChoiceCard key={d} type="checkbox" name="documents" checked={documents.includes(d)}
                onChange={(on) => setDocuments((all) => (on ? [...all, d] : all.filter((x) => x !== d)))}
                title={t(`apply.docs.${d}`, { defaultValue: docTypeFallback(d) })} />
            ))}
          </div>
          {shown.documents && <p id="docs-error" role="alert" className="mt-1.5 text-[13px] font-medium text-danger">{shown.documents}</p>}
          <div className="mt-2 flex items-end gap-2">
            <Field className="flex-1" label={t('categories.customDoc')} value={custom} maxLength={30} onChange={(e) => setCustom(e.target.value)} error={shown.custom}
              onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); addCustom() } }} />
            <Button type="button" variant="secondary" onClick={addCustom} className={shown.custom ? 'mb-6' : ''}>{t('categories.addDoc')}</Button>
          </div>
        </fieldset>
        {server.general && <p role="alert" className="text-[14px] text-danger">{server.general}</p>}
      </form>
    </Dialog>
  )
}
