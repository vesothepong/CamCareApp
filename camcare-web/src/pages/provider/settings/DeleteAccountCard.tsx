import { useMutation, useQuery } from '@tanstack/react-query'
import { Trash2 } from 'lucide-react'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Dialog } from '@/components/ui/dialog'
import { Field } from '@/components/ui/field'
import { Spinner } from '@/components/ui/spinner'
import { ErrorState, Skeleton } from '@/components/ui/states'
import { accountApi, deletionKey, type DeletionBlocker } from '@/lib/account'
import { ApiError } from '@/lib/api'
import { session } from '@/lib/session'

/**
 * Deleting the account. Name, phone, email, addresses and photos are removed and every session ends; bookings,
 * payments and reviews stay for the records, without the name. Open jobs, a refund owed or earnings not yet paid out
 * come first: the card lists them and keeps the button off until they are done.
 */
export function DeleteAccountCard() {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const check = useQuery({ queryKey: deletionKey, queryFn: accountApi.deletion })

  return (
    <Card className="border-danger/30 p-5 sm:p-6">
      <h2 className="flex items-center gap-2 text-[17px] font-semibold text-ink"><Trash2 aria-hidden className="size-5 text-danger" />{t('deleteAccount.title')}</h2>
      <p className="mt-2 text-[15px] text-ink">{t('deleteAccount.body')}</p>
      <p className="mt-1 text-[14px] text-muted">{t('deleteAccount.kept')}</p>
      {check.isPending ? (
        <Skeleton className="mt-4 h-11 w-48" />
      ) : check.isError ? (
        <div className="mt-3"><ErrorState message={check.error.message} onRetry={() => void check.refetch()} /></div>
      ) : (
        <>
          {check.data.blockers.length > 0 && (
            <div className="mt-4 rounded-[var(--radius-field)] bg-warning-tint px-4 py-3">
              <p className="text-[14px] font-semibold text-warning">{t('deleteAccount.blockedTitle')}</p>
              <ul className="mt-1.5 flex list-disc flex-col gap-1 pl-5 text-[14px] text-ink">
                {check.data.blockers.map((b) => <li key={b.code}><Blocker blocker={b} /></li>)}
              </ul>
            </div>
          )}
          <Button variant="secondary" className="mt-4 border-danger text-danger hover:bg-danger-tint" disabled={!check.data.canDelete} onClick={() => setOpen(true)}>
            <Trash2 aria-hidden />{t('deleteAccount.button')}
          </Button>
          {open && <ConfirmDialog needsPassword={check.data.needsPassword} onClose={() => setOpen(false)} />}
        </>
      )}
    </Card>
  )
}

function Blocker({ blocker }: { blocker: DeletionBlocker }) {
  const { t } = useTranslation()
  return (
    <>
      {blocker.message}
      {blocker.code === 'open_bookings' && (
        <>
          {blocker.bookingCodes.length > 0 && <span className="ml-1 font-medium tabular-nums">{blocker.bookingCodes.join(', ')}</span>}
          <Link to="/provider/bookings" className="ml-1 font-medium text-primary-dark hover:underline">{t('deleteAccount.seeBookings')}</Link>
        </>
      )}
      {blocker.code === 'unpaid_earnings' && (
        <Link to="/provider/earnings" className="ml-1 font-medium text-primary-dark hover:underline">{t('deleteAccount.seeEarnings')}</Link>
      )}
    </>
  )
}

function ConfirmDialog({ needsPassword, onClose }: { needsPassword: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const [password, setPassword] = useState('')
  const [typed, setTyped] = useState('')
  const word = t('deleteAccount.word')
  const remove = useMutation({
    mutationFn: () => accountApi.delete(needsPassword ? password : null),
    // Every session ended on the server; forgetting it here sends the person to the sign-in page with a note.
    onSuccess: () => session.accountDeleted(),
  })
  const passwordError = remove.error instanceof ApiError && remove.error.code === 'account.password' ? remove.error.message : null
  const other = remove.error && !passwordError ? remove.error.message : null
  const ready = typed.trim().toLowerCase() === word.toLowerCase() && (!needsPassword || password.length > 0)

  return (
    <Dialog open onOpenChange={(o) => { if (!o) onClose() }} title={t('deleteAccount.confirmTitle')} description={t('deleteAccount.confirmBody')}
      footer={<>
        <Button variant="ghost" onClick={onClose}>{t('common.cancel')}</Button>
        <Button variant="danger" disabled={!ready || remove.isPending} onClick={() => remove.mutate()}>{remove.isPending && <Spinner />}{t('deleteAccount.confirm')}</Button>
      </>}>
      <form className="flex flex-col gap-3" onSubmit={(e) => { e.preventDefault(); if (ready) remove.mutate() }}>
        {needsPassword && (
          <Field label={t('deleteAccount.password')} type="password" autoComplete="current-password" value={password}
            onChange={(e) => setPassword(e.target.value)} error={passwordError} />
        )}
        <Field label={t('deleteAccount.typeWord', { word })} value={typed} autoComplete="off" onChange={(e) => setTyped(e.target.value)} />
        {other && <p role="alert" className="text-[14px] font-medium text-danger">{other}</p>}
        <button type="submit" hidden />
      </form>
    </Dialog>
  )
}
