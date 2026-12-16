import { ShieldCheck } from 'lucide-react'
import QRCode from 'qrcode'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router'
import { AuthLayout } from '@/components/auth/AuthLayout'
import { Button } from '@/components/ui/button'
import { Field } from '@/components/ui/field'
import { Spinner } from '@/components/ui/spinner'
import { api, ApiError } from '@/lib/api'
import { session } from '@/lib/session'

type Enrollment = { secretBase32: string; otpAuthUri: string; qr: string }

/**
 * Shown instead of the admin area to an admin who has no authenticator yet (the first sign-in with the seeded
 * password). Once it is on, they sign in again with a code, which unlocks the admin routes.
 */
export function SetupAuthenticator() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const [enrollment, setEnrollment] = useState<Enrollment | null>(null)
  const [code, setCode] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [working, setWorking] = useState(false)
  const [done, setDone] = useState(false)
  const [copied, setCopied] = useState(false)

  async function start() {
    setWorking(true)
    setError(null)
    try {
      const answer = await api<{ secretBase32: string; otpAuthUri: string }>('admin/mfa/enroll', { method: 'POST' })
      const qr = await QRCode.toDataURL(answer.otpAuthUri, { margin: 1, width: 220, color: { dark: '#1E2230', light: '#FFFFFF' } })
      setEnrollment({ ...answer, qr })
    } catch (e) {
      setError(e instanceof ApiError ? e.message : String(e))
    } finally {
      setWorking(false)
    }
  }

  async function confirm(event: React.FormEvent) {
    event.preventDefault()
    setWorking(true)
    setError(null)
    try {
      await api('admin/mfa/confirm', { method: 'POST', body: { code } })
      setDone(true)
    } catch (e) {
      setError(e instanceof ApiError ? e.message : String(e))
    } finally {
      setWorking(false)
    }
  }

  async function signInAgain() {
    await session.signOut()
    navigate('/admin/sign-in', { replace: true })
  }

  return (
    <AuthLayout>
      <div className="flex flex-col gap-5">
        <div className="flex items-start gap-3">
          <span className="grid size-11 shrink-0 place-items-center rounded-full bg-primary-tint text-primary">
            <ShieldCheck aria-hidden className="size-6" />
          </span>
          <div>
            <h1 className="text-[20px] font-semibold text-ink">{t('mfa.title')}</h1>
            <p className="mt-1 text-[15px] text-muted">{done ? t('mfa.done') : t('mfa.body')}</p>
          </div>
        </div>

        {done ? (
          <Button onClick={() => void signInAgain()}>{t('mfa.signInAgain')}</Button>
        ) : !enrollment ? (
          <>
            <p className="text-[15px] text-ink">{t('mfa.needed')}</p>
            {error && <p role="alert" className="text-[13px] font-medium text-danger">{error}</p>}
            <Button onClick={() => void start()} disabled={working}>
              {working ? <Spinner /> : t('mfa.start')}
            </Button>
          </>
        ) : (
          <form onSubmit={confirm} noValidate className="flex flex-col gap-5">
            <ol className="flex flex-col gap-4 text-[15px] text-ink">
              <li className="flex flex-col gap-3">
                <span>1. {t('mfa.step1')}</span>
                <img src={enrollment.qr} alt={t('mfa.step1')} width={220} height={220} className="self-center rounded-xl border border-border" />
                <span className="text-[13px] text-muted">{t('mfa.manual')}</span>
                <div className="flex items-center gap-2">
                  <code className="flex-1 break-all rounded-[var(--radius-field)] bg-neutral-tint px-3 py-2 font-mono text-[13px]">{enrollment.secretBase32}</code>
                  <Button
                    size="sm"
                    variant="secondary"
                    onClick={() => {
                      void navigator.clipboard?.writeText(enrollment.secretBase32)
                      setCopied(true)
                    }}
                  >
                    {copied ? t('mfa.copied') : t('mfa.copy')}
                  </Button>
                </div>
              </li>
              <li>2. {t('mfa.step2')}</li>
            </ol>
            <Field
              label={t('auth.totpLabel')}
              error={error}
              inputMode="numeric"
              autoComplete="one-time-code"
              maxLength={6}
              value={code}
              onChange={(e) => setCode(e.target.value.replace(/\D/g, '').slice(0, 6))}
            />
            <Button type="submit" disabled={working || code.length !== 6}>
              {working ? <Spinner /> : t('mfa.confirm')}
            </Button>
          </form>
        )}
      </div>
    </AuthLayout>
  )
}
