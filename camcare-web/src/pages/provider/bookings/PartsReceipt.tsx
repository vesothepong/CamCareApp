import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Camera, ReceiptText } from 'lucide-react'
import { useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { ProofPhoto } from '@/components/ui/proof-photo'
import { Spinner } from '@/components/ui/spinner'
import type { Booking } from '@/lib/bookings'
import { preparePhoto } from '@/lib/chat'
import { maxReceipts } from '@/lib/checks'
import { money, type Language } from '@/lib/format'
import { moneyApi, type BookingMoney } from '@/lib/money'
import { moneyKey } from './MoneyPanel'

/** For a job with more than $20 of parts: the provider adds a photo of the receipt before marking the job done. */
export function PartsReceipt({ booking, money: data, language }: { booking: Booking; money: BookingMoney | undefined; language: Language }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const fileInput = useRef<HTMLInputElement>(null)
  const [photoBad, setPhotoBad] = useState(false)
  const add = useMutation({
    mutationFn: (photo: Blob) => moneyApi.addReceipt(booking.id, photo),
    onSuccess: (updated) => queryClient.setQueryData(moneyKey(booking.id), updated),
  })
  const urls = data?.receiptUrls ?? []
  if (!data || (!data.receiptNeeded && urls.length === 0)) return null
  const open = booking.status === 'paid' || booking.status === 'in_progress'

  async function pick(file: File) {
    const blob = await preparePhoto(file)
    setPhotoBad(!blob)
    if (blob) add.mutate(blob)
  }

  return (
    <Card className={`p-5 sm:p-6 ${data.receiptNeeded ? 'border-warning/40' : ''}`}>
      <h2 className="flex items-center gap-2 text-[17px] font-semibold text-ink">
        <ReceiptText aria-hidden className={`size-5 ${data.receiptNeeded ? 'text-warning' : 'text-primary'}`} />{t(data.receiptNeeded ? 'receipt.needed' : 'receipt.title')}
      </h2>
      <p className="mt-1 text-[14px] text-ink">
        {data.receiptNeeded ? t('receipt.body', { amount: money(data.partsTotal ?? 0, data.currency, language), name: booking.otherPartyName ?? t('bookings.theCustomer') }) : t('receipt.thanks')}
      </p>
      {urls.length > 0 && (
        <ul className="flex flex-wrap gap-3">{urls.map((url, i) => <li key={i}><ProofPhoto url={url} label={t('receipt.photo', { number: i + 1 })} /></li>)}</ul>
      )}
      {open && urls.length < maxReceipts && (
        <div className="mt-4">
          <input ref={fileInput} type="file" accept="image/*" className="hidden" aria-label={t('receipt.add')}
            onChange={(e) => { const f = e.target.files?.[0]; if (f) void pick(f); e.target.value = '' }} />
          <Button variant={data.receiptNeeded ? 'primary' : 'secondary'} disabled={add.isPending} onClick={() => fileInput.current?.click()}>
            {add.isPending ? <Spinner /> : <Camera aria-hidden />}{t(urls.length > 0 ? 'receipt.addAnother' : 'receipt.add')}
          </Button>
          {(photoBad || add.error) && <p role="alert" className="mt-2 text-[13px] font-medium text-danger">{photoBad ? t('chat.photoBad') : add.error!.message}</p>}
        </div>
      )}
    </Card>
  )
}
