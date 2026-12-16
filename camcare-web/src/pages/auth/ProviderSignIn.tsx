import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useLocation } from 'react-router'
import { AuthLayout } from '@/components/auth/AuthLayout'
import { Button } from '@/components/ui/button'
import { Field } from '@/components/ui/field'
import { Spinner } from '@/components/ui/spinner'
import { ApiError } from '@/lib/api'
import { displayPhone, normalizePhone } from '@/lib/phone'
import { session } from '@/lib/session'

const resendSeconds = 60

/** Providers sign in with their phone number and a 6-digit code, as customers do in the iOS app. */
export function ProviderSignIn() {
  const { t } = useTranslation()
  const location = useLocation()
  const expired = (location.state as { expired?: boolean } | null)?.expired
  const [phone, setPhone] = useState<string | null>(null)

  return (
    <AuthLayout footer={<Link to="/admin/sign-in" className="inline-flex min-h-11 items-center font-medium text-primary-dark hover:underline">{t('auth.adminLink')}</Link>}>
      {phone ? (
        <CodeStep phone={phone} onChangeNumber={() => setPhone(null)} />
      ) : (
        <PhoneStep expired={expired} onSent={setPhone} />
      )}
    </AuthLayout>
  )
}

function PhoneStep({ expired, onSent }: { expired?: boolean; onSent: (phone: string) => void }) {
  const { t } = useTranslation()
  const [typed, setTyped] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [sending, setSending] = useState(false)

  async function submit(event: React.FormEvent) {
    event.preventDefault()
    const phone = normalizePhone(typed)
    if (!phone) {
      setError(t('auth.phoneInvalid'))
      return
    }
    setSending(true)
    try {
      await session.requestCode(phone)
      onSent(phone)
    } catch (e) {
      setError(e instanceof ApiError ? e.message : String(e))
    } finally {
      setSending(false)
    }
  }

  return (
    <form onSubmit={submit} noValidate className="flex flex-col gap-5">
      <div>
        <h1 className="text-[22px] font-semibold text-ink">{t('auth.welcomeTitle')}</h1>
        <p className="mt-1.5 text-[15px] text-muted">{t('auth.welcomeBody')}</p>
      </div>
      {expired && (
        <p role="status" className="rounded-[var(--radius-field)] bg-warning-tint px-3.5 py-2.5 text-[14px] text-warning">
          {t('auth.expired')}
        </p>
      )}
      <Field
        label={t('auth.phoneLabel')}
        hint={t('auth.phoneHint')}
        error={error}
        type="tel"
        inputMode="tel"
        autoComplete="tel"
        placeholder="012 345 678"
        value={typed}
        onChange={(e) => {
          setTyped(e.target.value)
          if (error) setError(null)
        }}
        autoFocus
      />
      <Button type="submit" disabled={sending || typed.trim() === ''}>
        {sending ? <Spinner /> : t('auth.sendCode')}
      </Button>
      <p className="text-center text-[13px] text-muted">{t('auth.termsNote')}</p>
    </form>
  )
}

function CodeStep({ phone, onChangeNumber }: { phone: string; onChangeNumber: () => void }) {
  const { t } = useTranslation()
  const [code, setCode] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [checking, setChecking] = useState(false)
  const [resendIn, setResendIn] = useState(resendSeconds)
  const [notice, setNotice] = useState<string | null>(null)

  useEffect(() => {
    if (resendIn <= 0) return
    const timer = setTimeout(() => setResendIn((s) => s - 1), 1000)
    return () => clearTimeout(timer)
  }, [resendIn])

  async function submit(event: React.FormEvent) {
    event.preventDefault()
    setChecking(true)
    try {
      await session.verifyCode(phone, code)
      // The sign-in page redirects once the session says signed in.
    } catch (e) {
      setError(e instanceof ApiError ? e.message : String(e))
      setChecking(false)
    }
  }

  async function resend() {
    setError(null)
    try {
      await session.requestCode(phone)
      setResendIn(resendSeconds)
      setNotice(t('auth.codeResent'))
    } catch (e) {
      setError(e instanceof ApiError ? e.message : String(e))
    }
  }

  return (
    <form onSubmit={submit} noValidate className="flex flex-col gap-5">
      <div>
        <h1 className="text-[22px] font-semibold text-ink">{t('auth.codeTitle')}</h1>
        <p className="mt-1.5 text-[15px] text-muted">{t('auth.codeSentTo', { phone: displayPhone(phone) })}</p>
        {import.meta.env.DEV && <p className="mt-2 text-[13px] text-muted">{t('auth.devCodeHint')}</p>}
      </div>
      <Field
        label={t('auth.codeLabel')}
        error={error}
        inputMode="numeric"
        autoComplete="one-time-code"
        maxLength={6}
        className="[&_input]:text-center [&_input]:text-[22px] [&_input]:tracking-[0.4em]"
        value={code}
        onChange={(e) => {
          setCode(e.target.value.replace(/\D/g, '').slice(0, 6))
          if (error) setError(null)
        }}
        autoFocus
      />
      {notice && !error && <p role="status" className="text-[13px] text-success">{notice}</p>}
      <Button type="submit" disabled={checking || code.length !== 6}>
        {checking ? <Spinner /> : t('auth.verify')}
      </Button>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <Button variant="link" onClick={onChangeNumber}>
          {t('auth.changeNumber')}
        </Button>
        <Button variant="link" onClick={() => void resend()} disabled={resendIn > 0}>
          {resendIn > 0 ? t('auth.resendIn', { seconds: resendIn }) : t('auth.resend')}
        </Button>
      </div>
    </form>
  )
}
