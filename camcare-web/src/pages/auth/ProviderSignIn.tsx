import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useLocation } from 'react-router'
import { AuthLayout } from '@/components/auth/AuthLayout'
import { Button } from '@/components/ui/button'
import { Field } from '@/components/ui/field'
import { Spinner } from '@/components/ui/spinner'
import { ApiError } from '@/lib/api'
import { normalizePhone } from '@/lib/phone'
import { session } from '@/lib/session'

type Mode = 'signIn' | 'create' | 'forgot'

const minPassword = 8
const resendSeconds = 60

const message = (e: unknown) => (e instanceof ApiError ? e.message : String(e))

/** Providers sign in with email and password, create an account to apply, or reset a forgotten password by email. */
export function ProviderSignIn() {
  const { t } = useTranslation()
  const location = useLocation()
  const expired = (location.state as { expired?: boolean } | null)?.expired
  const [mode, setMode] = useState<Mode>('signIn')
  const [email, setEmail] = useState('')

  return (
    <AuthLayout footer={<Link to="/admin/sign-in" className="inline-flex min-h-11 items-center font-medium text-primary-dark hover:underline">{t('auth.adminLink')}</Link>}>
      {mode === 'signIn' && <SignInStep expired={expired} email={email} setEmail={setEmail} onMode={setMode} />}
      {mode === 'create' && <CreateStep email={email} setEmail={setEmail} onMode={setMode} />}
      {mode === 'forgot' && <ForgotStep email={email} setEmail={setEmail} onMode={setMode} />}
    </AuthLayout>
  )
}

type StepProps = { email: string; setEmail: (email: string) => void; onMode: (mode: Mode) => void }

function SignInStep({ expired, email, setEmail, onMode }: StepProps & { expired?: boolean }) {
  const { t } = useTranslation()
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [working, setWorking] = useState(false)

  async function submit(event: React.FormEvent) {
    event.preventDefault()
    setWorking(true)
    setError(null)
    try {
      await session.signInWithPassword(email.trim(), password)
      // The sign-in page redirects once the session says signed in.
    } catch (e) {
      setError(message(e))
      setWorking(false)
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
      <Field label={t('auth.email')} type="email" autoComplete="username" value={email} onChange={(e) => setEmail(e.target.value)} autoFocus />
      <div className="flex flex-col gap-1">
        <Field
          label={t('auth.password')}
          type="password"
          autoComplete="current-password"
          value={password}
          onChange={(e) => {
            setPassword(e.target.value)
            if (error) setError(null)
          }}
          error={error}
        />
        <Button variant="link" className="self-end" onClick={() => onMode('forgot')}>
          {t('auth.forgotLink')}
        </Button>
      </div>
      <Button type="submit" disabled={working || !email.trim() || !password}>
        {working ? <Spinner /> : t('auth.signIn')}
      </Button>
      <p className="text-center text-[14px] text-muted">
        {t('auth.newHere')}{' '}
        <Button variant="link" onClick={() => onMode('create')}>
          {t('auth.createLink')}
        </Button>
      </p>
    </form>
  )
}

function CreateStep({ email, setEmail, onMode }: StepProps) {
  const { t } = useTranslation()
  const [name, setName] = useState('')
  const [phone, setPhone] = useState('')
  const [password, setPassword] = useState('')
  const [phoneError, setPhoneError] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [working, setWorking] = useState(false)

  async function submit(event: React.FormEvent) {
    event.preventDefault()
    const normalized = normalizePhone(phone)
    if (!normalized) {
      setPhoneError(t('auth.phoneInvalid'))
      return
    }
    setWorking(true)
    setError(null)
    try {
      await session.register({ displayName: name.trim(), email: email.trim(), phone: normalized, password })
      // Signed in: a new account is not a provider yet, so the app opens the application page.
    } catch (e) {
      setError(message(e))
      setWorking(false)
    }
  }

  return (
    <form onSubmit={submit} noValidate className="flex flex-col gap-5">
      <div>
        <h1 className="text-[22px] font-semibold text-ink">{t('auth.createTitle')}</h1>
        <p className="mt-1.5 text-[15px] text-muted">{t('auth.createBody')}</p>
      </div>
      <Field label={t('auth.nameLabel')} autoComplete="name" value={name} onChange={(e) => setName(e.target.value)} autoFocus />
      <Field label={t('auth.email')} type="email" autoComplete="email" value={email} onChange={(e) => setEmail(e.target.value)} />
      <Field
        label={t('auth.phoneLabel')}
        hint={t('auth.phoneHint')}
        error={phoneError}
        type="tel"
        inputMode="tel"
        autoComplete="tel"
        placeholder="012 345 678"
        value={phone}
        onChange={(e) => {
          setPhone(e.target.value)
          if (phoneError) setPhoneError(null)
        }}
      />
      <Field
        label={t('auth.password')}
        hint={t('auth.passwordHint')}
        type="password"
        autoComplete="new-password"
        value={password}
        onChange={(e) => setPassword(e.target.value)}
      />
      {error && (
        <p role="alert" className="rounded-[var(--radius-field)] bg-danger-tint px-3.5 py-2.5 text-[14px] font-medium text-danger">
          {error}
        </p>
      )}
      <Button type="submit" disabled={working || !name.trim() || !email.trim() || !phone.trim() || password.length < minPassword}>
        {working ? <Spinner /> : t('auth.createButton')}
      </Button>
      <p className="text-center text-[13px] text-muted">{t('auth.termsNote')}</p>
      <p className="text-center text-[14px] text-muted">
        {t('auth.haveAccount')}{' '}
        <Button variant="link" onClick={() => onMode('signIn')}>
          {t('auth.signIn')}
        </Button>
      </p>
    </form>
  )
}

function ForgotStep({ email, setEmail, onMode }: StepProps) {
  const { t } = useTranslation()
  const [sent, setSent] = useState(false)
  const [code, setCode] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [working, setWorking] = useState(false)
  const [resendIn, setResendIn] = useState(0)

  useEffect(() => {
    if (resendIn <= 0) return
    const timer = setTimeout(() => setResendIn((s) => s - 1), 1000)
    return () => clearTimeout(timer)
  }, [resendIn])

  async function sendCode(event?: React.FormEvent) {
    event?.preventDefault()
    setWorking(true)
    setError(null)
    try {
      await session.requestPasswordReset(email.trim())
      setSent(true)
      setResendIn(resendSeconds)
    } catch (e) {
      setError(message(e))
    } finally {
      setWorking(false)
    }
  }

  async function reset(event: React.FormEvent) {
    event.preventDefault()
    setWorking(true)
    setError(null)
    try {
      await session.resetPassword(email.trim(), code, password)
    } catch (e) {
      setError(message(e))
      if (e instanceof ApiError && e.code === 'reset.invalid') setCode('')
      setWorking(false)
    }
  }

  if (!sent) {
    return (
      <form onSubmit={sendCode} noValidate className="flex flex-col gap-5">
        <div>
          <h1 className="text-[22px] font-semibold text-ink">{t('auth.forgotTitle')}</h1>
          <p className="mt-1.5 text-[15px] text-muted">{t('auth.forgotBody')}</p>
        </div>
        <Field label={t('auth.email')} type="email" autoComplete="username" value={email} onChange={(e) => setEmail(e.target.value)} error={error} autoFocus />
        <Button type="submit" disabled={working || !email.trim()}>
          {working ? <Spinner /> : t('auth.sendCode')}
        </Button>
        <Button variant="link" onClick={() => onMode('signIn')}>
          {t('auth.backToSignIn')}
        </Button>
      </form>
    )
  }

  return (
    <form onSubmit={reset} noValidate className="flex flex-col gap-5">
      <div>
        <h1 className="text-[22px] font-semibold text-ink">{t('auth.forgotTitle')}</h1>
        <p className="mt-1.5 text-[15px] text-muted">{t('auth.codeSentToEmail', { email: email.trim() })}</p>
        {import.meta.env.DEV && <p className="mt-2 text-[13px] text-muted">{t('auth.devEmailHint')}</p>}
      </div>
      <Field
        label={t('auth.codeLabel')}
        inputMode="numeric"
        autoComplete="one-time-code"
        maxLength={6}
        className="[&_input]:text-center [&_input]:text-[22px] [&_input]:tracking-[0.4em]"
        value={code}
        onChange={(e) => setCode(e.target.value.replace(/\D/g, '').slice(0, 6))}
        autoFocus
      />
      <Field
        label={t('auth.newPassword')}
        hint={t('auth.passwordHint')}
        type="password"
        autoComplete="new-password"
        value={password}
        onChange={(e) => setPassword(e.target.value)}
        error={error}
      />
      <Button type="submit" disabled={working || code.length !== 6 || password.length < minPassword}>
        {working ? <Spinner /> : t('auth.setPassword')}
      </Button>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <Button variant="link" onClick={() => onMode('signIn')}>
          {t('auth.backToSignIn')}
        </Button>
        <Button variant="link" onClick={() => void sendCode()} disabled={resendIn > 0 || working}>
          {resendIn > 0 ? t('auth.resendIn', { seconds: resendIn }) : t('auth.resend')}
        </Button>
      </div>
    </form>
  )
}
