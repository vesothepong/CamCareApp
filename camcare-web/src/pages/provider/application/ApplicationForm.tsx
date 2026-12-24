import { useMutation, useQuery } from '@tanstack/react-query'
import { Building2, CheckCircle2, FileText, Upload, User } from 'lucide-react'
import { useEffect, useMemo, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { ChoiceCard } from '@/components/ui/choice'
import { Field } from '@/components/ui/field'
import { Skeleton, ErrorState } from '@/components/ui/states'
import { Spinner } from '@/components/ui/spinner'
import { TextareaField } from '@/components/ui/textarea'
import { ApiError } from '@/lib/api'
import { prepareDocument, providerApi, type MyApplication, type ProviderType, type UploadedDocument } from '@/lib/provider'
import { cn } from '@/lib/utils'

type Upload = { state: 'uploading' } | { state: 'done'; doc: UploadedDocument; name: string } | { state: 'error'; message: string }

/**
 * The application to become a provider. Used for a first application and, prefilled, to fix a rejected one or to correct
 * one that is still waiting (then the documents already sent stay unless they are replaced).
 * Documents upload as soon as they are picked, so sending the application itself is quick.
 */
export function ApplicationForm({ previous, onSent, onDecided }: { previous?: MyApplication | null; onSent: () => void; onDecided?: () => void }) {
  const { t, i18n } = useTranslation()
  const changing = previous?.status === 'pending'
  const kept = (docType: string) => (changing ? previous.documents.find((d) => d.docType === docType && d.status === 'pending') : undefined)
  const [businessName, setBusinessName] = useState(previous?.businessName ?? '')
  const [type, setType] = useState<ProviderType>(previous?.type ?? 'individual')
  const [bio, setBio] = useState(previous?.bio ?? '')
  const [categoryIds, setCategoryIds] = useState<string[]>(previous?.categoryIds ?? [])
  const [uploads, setUploads] = useState<Record<string, Upload>>({})
  const [showErrors, setShowErrors] = useState(false)
  const summaryRef = useRef<HTMLParagraphElement>(null)

  const categories = useQuery({ queryKey: ['categories', i18n.language], queryFn: () => providerApi.categories(i18n.language) })
  const required = useQuery({
    queryKey: ['required-documents', [...categoryIds].sort()],
    queryFn: () => providerApi.requiredDocuments(categoryIds),
    enabled: categoryIds.length > 0,
  })
  const docTypes = useMemo(() => (categoryIds.length > 0 ? (required.data ?? []) : []), [categoryIds, required.data])

  const send = useMutation({
    mutationFn: () =>
      (changing ? providerApi.change : providerApi.submit)({
        businessName: businessName.trim(),
        type,
        bio: bio.trim() || null,
        categoryIds,
        documents: docTypes.flatMap((docType) => {
          const upload = uploads[docType]
          return upload?.state === 'done' ? [{ docType, fileKey: upload.doc.fileKey }] : []
        }),
      }),
    onSuccess: onSent,
    // An admin decided while this form was open: show the decision instead of a form that cannot be saved.
    onError: (e) => { if (e instanceof ApiError && e.code === 'provider.already_decided') onDecided?.() },
  })

  const errors = {
    businessName: businessName.trim() ? null : t('apply.businessNameRequired'),
    categories: categoryIds.length > 0 ? null : t('apply.categoriesRequired'),
    documents: Object.fromEntries(docTypes.map((d) => [d, uploads[d]?.state === 'done' || (kept(d) && uploads[d]?.state !== 'error') ? null : t('apply.documentRequired')])),
  }
  const valid = !errors.businessName && !errors.categories && Object.values(errors.documents).every((e) => !e) && !required.isFetching

  async function pick(docType: string, file: File) {
    const prepared = await prepareDocument(file)
    if ('error' in prepared) {
      setUploads((u) => ({ ...u, [docType]: { state: 'error', message: t(prepared.error === 'size' ? 'apply.fileSize' : 'apply.fileType') } }))
      return
    }
    setUploads((u) => ({ ...u, [docType]: { state: 'uploading' } }))
    try {
      const doc = await providerApi.uploadDocument(docType, prepared.blob, prepared.name)
      setUploads((u) => ({ ...u, [docType]: { state: 'done', doc, name: file.name } }))
    } catch (e) {
      setUploads((u) => ({ ...u, [docType]: { state: 'error', message: e instanceof ApiError ? e.message : String(e) } }))
    }
  }

  function submit(event: React.FormEvent) {
    event.preventDefault()
    if (!valid) {
      setShowErrors(true)
      summaryRef.current?.focus()
      return
    }
    send.mutate()
  }

  useEffect(() => {
    if (send.isError) summaryRef.current?.focus()
  }, [send.isError])

  const serverError = send.error instanceof ApiError ? send.error : null
  const summary = serverError ? serverError.message : showErrors && !valid ? t('apply.fixErrors') : null

  return (
    <form onSubmit={submit} noValidate className="flex flex-col gap-5">
      <p ref={summaryRef} tabIndex={-1} role={summary ? 'alert' : undefined}
        className={cn('rounded-[var(--radius-field)] bg-danger-tint px-4 py-3 text-[14px] font-medium text-danger focus:outline-none', !summary && 'hidden')}>
        {summary}
      </p>

      <Section number={1} title={t('apply.step1')}>
        <Field
          label={t('apply.businessName')}
          hint={t('apply.businessNameHint')}
          error={showErrors ? errors.businessName ?? serverError?.fields.businessName?.[0] : null}
          value={businessName}
          maxLength={150}
          autoComplete="organization"
          onChange={(e) => setBusinessName(e.target.value)}
        />
        <fieldset className="flex min-w-0 flex-col gap-2">
          <legend className="mb-1.5 text-[13px] font-medium text-ink">{t('apply.type')}</legend>
          <div className="grid gap-2 sm:grid-cols-2">
            <ChoiceCard type="radio" name="type" checked={type === 'individual'} onChange={() => setType('individual')}
              title={t('apply.individual')} description={t('apply.individualHint')} icon={<User className="size-5" />} />
            <ChoiceCard type="radio" name="type" checked={type === 'company'} onChange={() => setType('company')}
              title={t('apply.company')} description={t('apply.companyHint')} icon={<Building2 className="size-5" />} />
          </div>
        </fieldset>
        <TextareaField label={t('apply.bio')} hint={t('apply.bioHint')} value={bio} maxLength={2000} count onChange={(e) => setBio(e.target.value)} />
      </Section>

      <Section number={2} title={t('apply.step2')} description={t('apply.categoriesHint')}>
        {categories.isPending ? (
          <div className="grid gap-2 sm:grid-cols-2">{[0, 1, 2, 3].map((i) => <Skeleton key={i} className="h-14" />)}</div>
        ) : categories.isError ? (
          <ErrorState message={(categories.error as Error).message} onRetry={() => void categories.refetch()} />
        ) : (
          <fieldset className="min-w-0">
            <legend className="sr-only">{t('apply.step2')}</legend>
            <div className="grid gap-2 sm:grid-cols-2">
              {categories.data.map((category) => (
                <ChoiceCard
                  key={category.id}
                  type="checkbox"
                  name="categories"
                  title={category.name}
                  checked={categoryIds.includes(category.id)}
                  onChange={(on) => setCategoryIds((ids) => (on ? [...ids, category.id] : ids.filter((id) => id !== category.id)))}
                />
              ))}
            </div>
            {showErrors && errors.categories && <p role="alert" className="mt-2 text-[13px] font-medium text-danger">{errors.categories}</p>}
          </fieldset>
        )}
      </Section>

      <Section number={3} title={t('apply.step3')} description={t('apply.documentsHint')}>
        {categoryIds.length === 0 ? (
          <p className="text-[15px] text-muted">{t('apply.documentsChooseFirst')}</p>
        ) : required.isPending ? (
          <Skeleton className="h-20" />
        ) : (
          <ul className="flex flex-col gap-3">
            {docTypes.map((docType) => (
              <DocumentRow
                key={docType}
                docType={docType}
                upload={uploads[docType]}
                kept={!!kept(docType)}
                error={showErrors ? errors.documents[docType] : null}
                onPick={(file) => void pick(docType, file)}
              />
            ))}
          </ul>
        )}
      </Section>

      <Button type="submit" disabled={send.isPending || Object.values(uploads).some((u) => u.state === 'uploading')} className="sm:self-end sm:min-w-56">
        {send.isPending ? <Spinner label={t('apply.submitting')} className="text-white" /> : t(changing ? 'apply.saveChanges' : 'apply.submit')}
      </Button>
    </form>
  )
}

function Section({ number, title, description, children }: { number: number; title: string; description?: string; children: React.ReactNode }) {
  return (
    <Card className="p-5 sm:p-6">
      <div className="mb-4 flex items-start gap-3">
        <span aria-hidden className="grid size-8 shrink-0 place-items-center rounded-full bg-primary-tint text-[14px] font-semibold text-primary-dark">{number}</span>
        <div>
          <h2 className="text-[17px] font-semibold text-ink">{title}</h2>
          {description && <p className="mt-0.5 text-[14px] text-muted">{description}</p>}
        </div>
      </div>
      <div className="flex flex-col gap-5">{children}</div>
    </Card>
  )
}

function DocumentRow({ docType, upload, kept, error, onPick }: { docType: string; upload?: Upload; kept: boolean; error: string | null; onPick: (file: File) => void }) {
  const { t, i18n } = useTranslation()
  const input = useRef<HTMLInputElement>(null)
  const known = i18n.exists(`apply.docs.${docType}`)
  const title = known ? t(`apply.docs.${docType}`) : docType.replaceAll('_', ' ')
  const hint = i18n.exists(`apply.docs.${docType}Hint`) ? t(`apply.docs.${docType}Hint`) : undefined
  const sent = kept && !upload
  const has = upload?.state === 'done' || kept
  const message = upload?.state === 'error' ? upload.message : error

  return (
    <li className={cn('flex flex-col gap-3 rounded-[var(--radius-control)] border-[1.5px] p-4 sm:flex-row sm:items-center',
      message ? 'border-danger' : upload?.state === 'done' || sent ? 'border-success/40 bg-success-tint/40' : 'border-border')}>
      <span aria-hidden className={cn('grid size-10 shrink-0 place-items-center rounded-full', upload?.state === 'done' || sent ? 'bg-success-tint text-success' : 'bg-neutral-tint text-muted')}>
        {upload?.state === 'done' || sent ? <CheckCircle2 className="size-5" /> : <FileText className="size-5" />}
      </span>
      <div className="min-w-0 flex-1">
        <p className="text-[15px] font-medium text-ink">{title}</p>
        {upload?.state === 'done' ? (
          <p className="truncate text-[13px] text-success">{t('apply.uploaded')}: {upload.name}</p>
        ) : sent ? (
          <p className="text-[13px] text-success">{t('apply.alreadySent')}</p>
        ) : hint ? (
          <p className="text-[13px] text-muted">{hint}</p>
        ) : null}
        {message && <p role="alert" className="mt-1 text-[13px] font-medium text-danger">{message}</p>}
      </div>
      <input
        ref={input}
        type="file"
        accept="image/jpeg,image/png,image/heic,application/pdf"
        className="sr-only"
        tabIndex={-1}
        aria-hidden
        onChange={(e) => {
          const file = e.target.files?.[0]
          if (file) onPick(file)
          e.target.value = ''
        }}
      />
      <Button variant="secondary" size="sm" className="min-h-11 shrink-0" disabled={upload?.state === 'uploading'} onClick={() => input.current?.click()}
        aria-label={`${has ? t('apply.replace') : t('apply.upload')}: ${title}`}>
        {upload?.state === 'uploading' ? <Spinner label={t('apply.uploading')} /> : (<><Upload />{has ? t('apply.replace') : t('apply.upload')}</>)}
      </Button>
    </li>
  )
}
