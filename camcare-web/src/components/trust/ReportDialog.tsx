import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { ChoiceCard } from '@/components/ui/choice'
import { Dialog } from '@/components/ui/dialog'
import { Spinner } from '@/components/ui/spinner'
import { TextareaField } from '@/components/ui/textarea'
import { detailsProblem, maxDetails, myReportsKey, trustApi, type MyReport, type ReportReason } from '@/lib/trust'

type Subject = { bookingId: string; reviewId?: undefined } | { reviewId: string; bookingId?: undefined }

/**
 * Reports the other side of a booking, or a review. The person picks one reason (radio cards), can add details
 * ("other" needs a sentence), and is told the other side never learns who reported them.
 */
export function ReportDialog({ open, onOpenChange, subject, reasons, title, hint, onSent }: {
  open: boolean
  onOpenChange: (open: boolean) => void
  subject: Subject
  reasons: ReportReason[]
  title: string
  hint: string
  onSent?: (report: MyReport) => void
}) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const [reason, setReason] = useState<ReportReason | null>(null)
  const [details, setDetails] = useState('')
  const [tried, setTried] = useState(false)
  const problem = detailsProblem(reason, details)
  const send = useMutation({
    mutationFn: () => trustApi.report({ ...subject, reason: reason!, details: details.trim() || undefined }),
    onSuccess: (report) => {
      queryClient.setQueryData<MyReport[]>(myReportsKey, (list) => [report, ...(list ?? [])])
      void queryClient.invalidateQueries({ queryKey: myReportsKey })
      onSent?.(report)
      close(false)
    },
  })

  function close(next: boolean) {
    if (!next) {
      setReason(null)
      setDetails('')
      setTried(false)
      send.reset()
    }
    onOpenChange(next)
  }

  function submit(e: React.FormEvent) {
    e.preventDefault()
    setTried(true)
    if (!reason || problem) return
    send.mutate()
  }

  const formId = 'report-form'
  return (
    <Dialog open={open} onOpenChange={close} title={title} description={hint}
      footer={<>
        <Button variant="ghost" onClick={() => close(false)}>{t('common.cancel')}</Button>
        <Button type="submit" form={formId} variant="danger" disabled={send.isPending}>{send.isPending && <Spinner />}{t('trust.send')}</Button>
      </>}>
      <form id={formId} onSubmit={submit} noValidate className="flex flex-col gap-4">
        <fieldset className="flex flex-col gap-2">
          <legend className="mb-2 text-[15px] font-semibold text-ink">{t('trust.whatHappened')}</legend>
          {reasons.map((r) => (
            <ChoiceCard key={r} type="radio" name="report-reason" checked={reason === r} onChange={() => setReason(r)} title={t(`trust.form.${r}`)} />
          ))}
          {tried && !reason && <p role="alert" className="text-[14px] text-danger">{t('trust.chooseReason')}</p>}
        </fieldset>
        <TextareaField label={t('trust.details')} hint={t(reason === 'other' ? 'trust.detailsNeededHint' : 'trust.detailsHint')} value={details}
          onChange={(e) => setDetails(e.target.value)} maxLength={maxDetails} count rows={3}
          error={tried && problem ? t(problem === 'needed' ? 'trust.detailsNeeded' : 'trust.detailsTooLong') : null} />
        {reason === 'unsafe' && <p className="rounded-[var(--radius-control)] bg-danger-tint/60 p-3 text-[14px] font-medium text-ink">{t('trust.danger')}</p>}
        {send.error && <p role="alert" className="text-[14px] text-danger">{send.error.message}</p>}
      </form>
    </Dialog>
  )
}
