import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Camera, X } from 'lucide-react'
import { useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { ChoiceCard } from '@/components/ui/choice'
import { Dialog } from '@/components/ui/dialog'
import { Spinner } from '@/components/ui/spinner'
import { TextareaField } from '@/components/ui/textarea'
import type { Booking } from '@/lib/bookings'
import { preparePhoto } from '@/lib/chat'
import { money, time, type Language } from '@/lib/format'
import { moneyApi, type BookingMoney, type ProblemKind, type ProblemOption } from '@/lib/money'
import { maxProblemText, openOptions, problemProblem } from '@/lib/problem'
import { moneyKey } from './MoneyPanel'

/**
 * A paid job can't just be cancelled by the provider. Here they say what is wrong; every choice shows what it does with
 * the money before anything is sent. Only "I can't do this job" is final at once; for the others the customer is asked.
 */
export function ReportProblemDialog({ booking, options, name, now, language, open, onOpenChange, onSent }: {
  booking: Booking
  options: ProblemOption[]
  name: string
  now: Date
  language: Language
  open: boolean
  onOpenChange: (open: boolean) => void
  onSent: (kind: ProblemKind) => void
}) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const fileInput = useRef<HTMLInputElement>(null)
  const [kind, setKind] = useState<ProblemKind | null>(null)
  const [text, setText] = useState('')
  const [photo, setPhoto] = useState<{ blob: Blob; preview: string } | null>(null)
  const [photoBad, setPhotoBad] = useState(false)
  const [tried, setTried] = useState(false)
  const missing = problemProblem(kind, text, photo !== null)
  const send = useMutation({
    mutationFn: () => moneyApi.reportProblem(booking.id, kind!, text.trim(), kind === 'cant_do' ? null : photo!.blob),
    onSuccess: (updated: BookingMoney) => {
      queryClient.setQueryData(moneyKey(booking.id), updated)
      for (const key of [['booking', booking.id], ['provider-bookings'], ['payouts'], ['extra-work', booking.id]]) void queryClient.invalidateQueries({ queryKey: key })
      onSent(kind!)
      close(false)
    },
  })

  function removePhoto() {
    if (photo) URL.revokeObjectURL(photo.preview)
    setPhoto(null)
  }

  function close(next: boolean) {
    if (!next) {
      setKind(null)
      setText('')
      removePhoto()
      setPhotoBad(false)
      setTried(false)
      send.reset()
    }
    onOpenChange(next)
  }

  async function pick(file: File) {
    const blob = await preparePhoto(file)
    setPhotoBad(!blob)
    if (!blob) return
    removePhoto()
    setPhoto({ blob, preview: URL.createObjectURL(blob) })
  }

  function submit(e: React.FormEvent) {
    e.preventDefault()
    setTried(true)
    if (!missing) send.mutate()
  }

  const describe = (o: ProblemOption) => o.allowed
    ? t(`problem.effect.${o.kind}`, { name, refund: money(o.refund, booking.currency, language), keeps: money(o.providerKeeps, booking.currency, language) })
    : t(`problem.from.${o.kind}`, { time: o.from ? time(o.from, language) : '' })
  const formId = 'problem-form'

  return (
    <Dialog open={open} onOpenChange={close} title={t('problem.title')} description={t('problem.body')}
      footer={<>
        <Button variant="secondary" onClick={() => close(false)}>{t('common.cancel')}</Button>
        <Button type="submit" form={formId} variant={kind === 'cant_do' ? 'danger' : 'primary'} disabled={send.isPending}>
          {send.isPending ? <Spinner /> : t(kind === 'cant_do' ? 'problem.sendCantDo' : 'problem.send')}
        </Button>
      </>}>
      <form id={formId} onSubmit={submit} noValidate className="flex flex-col gap-4">
        <fieldset className="flex flex-col gap-2">
          <legend className="mb-2 text-[15px] font-semibold text-ink">{t('problem.what')}</legend>
          {openOptions(options, now).map((o) => (
            <ChoiceCard key={o.kind} type="radio" name="problem-kind" checked={kind === o.kind} disabled={!o.allowed} onChange={() => setKind(o.kind)}
              title={t(`problem.kind.${o.kind}`)} description={describe(o)} />
          ))}
          {tried && missing === 'kind' && <p role="alert" className="text-[13px] font-medium text-danger">{t('problem.chooseKind')}</p>}
        </fieldset>
        <TextareaField label={t('problem.text')} hint={t('problem.textHint', { name })} value={text} maxLength={maxProblemText} rows={3}
          onChange={(e) => setText(e.target.value)} error={tried && missing === 'text' ? t('problem.textShort') : null} />
        {kind !== null && kind !== 'cant_do' && (
          <div>
            <input ref={fileInput} type="file" accept="image/*" className="hidden" aria-label={t('problem.addPhoto')}
              onChange={(e) => { const f = e.target.files?.[0]; if (f) void pick(f); e.target.value = '' }} />
            {photo ? (
              <div className="flex items-center gap-3">
                <img src={photo.preview} alt={t('problem.yourPhoto')} className="size-24 rounded-[var(--radius-field)] bg-neutral-tint object-cover" />
                <Button type="button" variant="ghost" size="sm" className="min-h-11" onClick={removePhoto}><X aria-hidden />{t('problem.removePhoto')}</Button>
              </div>
            ) : (
              <Button type="button" variant="secondary" onClick={() => fileInput.current?.click()}><Camera aria-hidden />{t('problem.addPhoto')}</Button>
            )}
            <p className="mt-1.5 text-[13px] text-muted">{t('problem.photoHint', { name })}</p>
            {photoBad && <p role="alert" className="mt-1 text-[13px] font-medium text-danger">{t('chat.photoBad')}</p>}
            {tried && missing === 'photo' && !photoBad && <p role="alert" className="mt-1 text-[13px] font-medium text-danger">{t('problem.photoNeeded')}</p>}
          </div>
        )}
        {booking.status === 'in_progress' && <p className="text-[13px] text-muted">{t('problem.extraInstead')}</p>}
        {send.error && <p role="alert" className="text-[14px] font-medium text-danger">{send.error.message}</p>}
      </form>
    </Dialog>
  )
}
