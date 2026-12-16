import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useLocation } from 'react-router'
import { AuthLayout } from '@/components/auth/AuthLayout'
import { Button } from '@/components/ui/button'
import { Field } from '@/components/ui/field'
import { Spinner } from '@/components/ui/spinner'
import { ApiError } from '@/lib/api'
import { session } from '@/lib/session'

/** Admins: email and password, then the code from their authenticator app when the backend asks for it. */
export function AdminSignIn() {
  const { t } = useTranslation()
  const location = useLocation()
  const expired = (location.state as { expired?: boolean } | null)?.expired
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [totp, setTotp] = useState('')
  const [needsTotp, setNeedsTotp] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [working, setWorking] = useState(false)

  async function submit(event: React.FormEvent) {
    event.preventDefault()
    setWorking(true)
    setError(null)
    try {
      await session.signInWithPassword(email.trim(), password, needsTotp ? totp : undefined)
    } catch (e) {
      if (e instanceof ApiError && e.code === 'auth.mfa_required') {
        setNeedsTotp(true)
      } else {
        setError(e instanceof ApiError ? e.message : String(e))
        if (needsTotp) setTotp('')
      }
    } finally {
      setWorking(false)
    }
  }

  return (
    <AuthLayout footer={<Link to="/sign-in" className="inline-flex min-h-11 items-center font-medium text-primary-dark hover:underline">{t('auth.providerLink')}</Link>}>
      <form onSubmit={submit} noValidate className="flex flex-col gap-5">
        <div>
          <h1 className="text-[22px] font-semibold text-ink">{t('auth.adminTitle')}</h1>
          <p className="mt-1.5 text-[15px] text-muted">{t('auth.adminBody')}</p>
        </div>
        {expired && (
          <p role="status" className="rounded-[var(--radius-field)] bg-warning-tint px-3.5 py-2.5 text-[14px] text-warning">
            {t('auth.expired')}
          </p>
        )}
        <Field label={t('auth.email')} type="email" autoComplete="username" value={email} onChange={(e) => setEmail(e.target.value)} autoFocus readOnly={needsTotp} />
        <Field
          label={t('auth.password')}
          type="password"
          autoComplete="current-password"
          value={password}
          onChange={(e) => setPassword(e.target.value)}
          readOnly={needsTotp}
          error={needsTotp ? null : error}
        />
        {needsTotp && (
          <Field
            label={t('auth.totpLabel')}
            hint={t('auth.totpHint')}
            error={error}
            inputMode="numeric"
            autoComplete="one-time-code"
            maxLength={6}
            value={totp}
            onChange={(e) => setTotp(e.target.value.replace(/\D/g, '').slice(0, 6))}
            autoFocus
          />
        )}
        <Button type="submit" disabled={working || !email.trim() || !password || (needsTotp && totp.length !== 6)}>
          {working ? <Spinner /> : t('auth.signIn')}
        </Button>
      </form>
    </AuthLayout>
  )
}
