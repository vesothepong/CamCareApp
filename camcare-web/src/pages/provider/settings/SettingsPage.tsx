import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Check, LogOut, ShieldCheck } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router'
import { PageHeader } from '@/components/layout/PageHeader'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { ChoiceCard } from '@/components/ui/choice'
import { Dialog } from '@/components/ui/dialog'
import { Field } from '@/components/ui/field'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { Spinner } from '@/components/ui/spinner'
import { TextareaField } from '@/components/ui/textarea'
import { setLanguage } from '@/i18n'
import { api } from '@/lib/api'
import { displayPhone } from '@/lib/phone'
import { providerApi, type MyApplication } from '@/lib/provider'
import { session, useSession, type Me } from '@/lib/session'
import { myApplicationKey, useMyApplication } from '../application/useMyApplication'
import { DeleteAccountCard } from './DeleteAccountCard'
import { HelpCard } from './HelpCard'
import { PhotosCard } from './PhotosCard'
import { TelegramCard } from './TelegramCard'

const maxBio = 2000

/** /provider/settings: the public description, the person's name and language, and signing out everywhere. */
export function SettingsPage() {
  const { t } = useTranslation()
  const state = useSession()
  const application = useMyApplication()
  if (state.status !== 'signedIn') return null

  return (
    <div className="max-w-3xl">
      <PageHeader title={t('settings.title')} description={t('settings.description')} />
      <div className="flex flex-col gap-5">
        {application.isPending ? <Skeleton className="h-72" />
          : application.isError ? <Card><ErrorState message={application.error.message} onRetry={() => void application.refetch()} /></Card>
          : application.data ? <><BusinessCard application={application.data} /><PhotosCard /></> : null}
        <PersonCard me={state.me} />
        <LanguageCard me={state.me} />
        <TelegramCard />
        <SecurityCard me={state.me} />
        <HelpCard />
        <DeleteAccountCard />
      </div>
    </div>
  )
}

function Saved({ show }: { show: boolean }) {
  const { t } = useTranslation()
  return (
    <span role="status" className="inline-flex items-center gap-1 text-[14px] font-medium text-success">
      {show && <><Check aria-hidden className="size-4" />{t('settings.saved')}</>}
    </span>
  )
}

function BusinessCard({ application }: { application: MyApplication }) {
  const { t, i18n } = useTranslation()
  const queryClient = useQueryClient()
  const [bio, setBio] = useState(application.bio ?? '')
  const [saved, setSaved] = useState(false)
  const categories = useQuery({ queryKey: ['categories', i18n.language], queryFn: () => providerApi.categories(i18n.language) })
  const save = useMutation({
    mutationFn: () => api<MyApplication>('provider/profile', { method: 'PATCH', body: { bio: bio.trim() || null } }),
    onSuccess: (updated) => {
      queryClient.setQueryData(myApplicationKey, updated)
      setBio(updated.bio ?? '')
      setSaved(true)
    },
  })
  const changed = (application.bio ?? '') !== bio.trim()
  const names = application.categoryIds.map((id) => categories.data?.find((c) => c.id === id)?.name).filter(Boolean)

  return (
    <Card className="p-5 sm:p-6">
      <h2 className="text-[17px] font-semibold text-ink">{t('settings.business')}</h2>
      <dl className="mt-3 grid gap-3 sm:grid-cols-2">
        <div>
          <dt className="text-[13px] text-muted">{t('settings.businessName')}</dt>
          <dd className="text-[15px] font-medium text-ink">{application.businessName}</dd>
        </div>
        <div>
          <dt className="text-[13px] text-muted">{t('settings.type')}</dt>
          <dd className="text-[15px] font-medium text-ink">{t(`apply.${application.type}`)}</dd>
        </div>
        <div className="sm:col-span-2">
          <dt className="text-[13px] text-muted">{t('settings.categories')}</dt>
          <dd className="mt-1 flex flex-wrap gap-1.5">
            {names.map((n) => <span key={n} className="rounded-full bg-primary-tint px-3 py-1 text-[13px] font-medium text-primary-dark">{n}</span>)}
          </dd>
        </div>
      </dl>
      <p className="mt-3 text-[13px] text-muted">{t('settings.checkedNote')}</p>
      <form className="mt-5 flex flex-col gap-3" onSubmit={(e) => { e.preventDefault(); setSaved(false); save.mutate() }}>
        <TextareaField label={t('settings.bio')} hint={t('settings.bioHint')} value={bio} maxLength={maxBio} count rows={5}
          error={save.error?.message ?? null} onChange={(e) => { setBio(e.target.value); setSaved(false) }} />
        <div className="flex flex-wrap items-center gap-3">
          <Button type="submit" disabled={!changed || save.isPending}>{save.isPending && <Spinner />}{t('settings.saveBio')}</Button>
          <Saved show={saved && !changed} />
          <Link to="/provider/services" className="ml-auto inline-flex min-h-11 items-center text-[14px] font-medium text-primary-dark hover:underline">{t('settings.servicesLink')} →</Link>
        </div>
      </form>
    </Card>
  )
}

function PersonCard({ me }: { me: Me }) {
  const { t } = useTranslation()
  const [name, setName] = useState(me.displayName)
  const [saved, setSaved] = useState(false)
  const save = useMutation({ mutationFn: () => session.updateMe({ displayName: name.trim() }), onSuccess: () => setSaved(true) })
  const empty = !name.trim()
  return (
    <Card className="p-5 sm:p-6">
      <h2 className="text-[17px] font-semibold text-ink">{t('settings.you')}</h2>
      <form className="mt-3 flex flex-col gap-3" onSubmit={(e) => { e.preventDefault(); if (!empty) { setSaved(false); save.mutate() } }}>
        <Field label={t('settings.name')} hint={t('settings.nameHint')} value={name} maxLength={100} autoComplete="name"
          error={empty ? t('settings.nameRequired') : save.error?.message ?? null} onChange={(e) => { setName(e.target.value); setSaved(false) }} />
        <div className="flex items-center gap-3">
          <Button type="submit" variant="secondary" disabled={empty || name.trim() === me.displayName || save.isPending}>{save.isPending && <Spinner />}{t('settings.saveName')}</Button>
          <Saved show={saved && name.trim() === me.displayName} />
        </div>
      </form>
    </Card>
  )
}

function LanguageCard({ me }: { me: Me }) {
  const { t, i18n } = useTranslation()
  const current = i18n.language === 'km' ? 'km' : 'en'
  const [error, setError] = useState<string | null>(null)
  const choose = async (language: 'en' | 'km') => {
    setLanguage(language)
    setError(null)
    try {
      if (me.language !== language) await session.updateMe({ language })
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e))
    }
  }
  return (
    <Card className="p-5 sm:p-6">
      <fieldset className="min-w-0">
        <legend className="text-[17px] font-semibold text-ink">{t('settings.language')}</legend>
        <p className="mb-3 mt-1 text-[14px] text-muted">{t('settings.languageHint')}</p>
        <div className="grid gap-2 sm:grid-cols-2">
          {(['en', 'km'] as const).map((l) => (
            <ChoiceCard key={l} type="radio" name="language" checked={current === l} onChange={() => void choose(l)}
              title={<span lang={l}>{t(`language.${l}`)}</span>} />
          ))}
        </div>
        {error && <p role="alert" className="mt-2 text-[14px] text-danger">{error}</p>}
      </fieldset>
    </Card>
  )
}

function SecurityCard({ me }: { me: Me }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const [open, setOpen] = useState(false)
  const out = useMutation({ mutationFn: () => session.signOutEverywhere(), onSuccess: () => void navigate('/sign-in', { replace: true }) })
  return (
    <Card className="p-5 sm:p-6">
      <h2 className="flex items-center gap-2 text-[17px] font-semibold text-ink"><ShieldCheck aria-hidden className="size-5 text-primary" />{t('settings.security')}</h2>
      {me.phone && (
        <p className="mt-3 text-[15px] text-ink">{t('settings.phone')}: <span className="font-medium">{displayPhone(me.phone)}</span></p>
      )}
      <p className="mt-1 text-[13px] text-muted">{t('settings.phoneNote')}</p>
      <Button variant="secondary" className="mt-4 border-danger text-danger hover:bg-danger-tint" onClick={() => setOpen(true)}>
        <LogOut aria-hidden />{t('settings.signOutEverywhere')}
      </Button>
      <Dialog open={open} onOpenChange={setOpen} title={t('settings.signOutTitle')} description={t('settings.signOutBody')}
        footer={<>
          <Button variant="ghost" onClick={() => setOpen(false)}>{t('common.cancel')}</Button>
          <Button variant="danger" disabled={out.isPending} onClick={() => out.mutate()}>{out.isPending && <Spinner />}{t('settings.signOutEverywhere')}</Button>
        </>}>
        {out.error && <p role="alert" className="text-[14px] text-danger">{out.error.message}</p>}
      </Dialog>
    </Card>
  )
}
