import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import '@/i18n'
import type { Booking } from '@/lib/bookings'
import type { AdminMoney, BookingMoney, ProviderPayouts } from '@/lib/money'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'

afterEach(() => vi.unstubAllGlobals())

const verified = { providerId: 'p1', status: 'verified', businessName: 'Sokha Cool Air', type: 'individual', bio: null, categoryIds: ['c-ac'], documents: [], decisionNote: null, submittedAt: null, verifiedAt: '2026-12-01T00:00:00Z' }
const emptyEarnings = { month: '2026-12', balances: [], months: [], items: [] }

async function renderApp(path: string, routes: Parameters<typeof fakeApi>[0], roles = ['customer', 'provider'], me: Record<string, unknown> = {}) {
  const api = fakeApi({
    'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
    'GET /api/v1/me': () => ({ status: 200, body: sampleMe(roles, me) }),
    'GET /api/v1/provider/application': () => ({ status: 200, body: verified }),
    'GET /api/v1/conversations': () => ({ status: 200, body: { items: [], total: 0, page: 1, pageSize: 50 } }),
    'GET /api/v1/admin/provider-applications': () => ({ status: 200, body: [] }),
    ...routes,
  })
  vi.resetModules()
  const { session } = await import('@/lib/session')
  const { router } = await import('@/router')
  const memory = createMemoryRouter(router.routes, { initialEntries: [path] })
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><RouterProvider router={memory} /></QueryClientProvider>)
  await session.restore()
  return api
}

const body = (init: RequestInit) => JSON.parse(String(init.body))

describe('provider payouts', () => {
  const noAccount: ProviderPayouts = { account: null, balances: [{ currency: 'USD', earned: 69.6, paidOut: 0, available: 69.6, clearing: 0, owed: 0 }], history: [], schedule: 'Every Monday', nextPayoutOn: '2026-12-28' }

  it('shows what is ready to pay out, asks for an account, and saves it with only the last digits coming back', async () => {
    const user = userEvent.setup()
    const saved: ProviderPayouts = {
      ...noAccount,
      account: { type: 'bank', bankName: 'ABA', accountName: 'Sokha Chan', accountNumberMasked: '•••• 3456', updatedAt: '2026-12-21T00:00:00Z' },
    }
    const { calls } = await renderApp('/provider/earnings', {
      'GET /api/v1/provider/earnings': () => ({ status: 200, body: emptyEarnings }),
      'GET /api/v1/provider/payouts': () => ({ status: 200, body: noAccount }),
      'PUT /api/v1/provider/payout-account': () => ({ status: 200, body: saved }),
    })
    const section = await screen.findByRole('region', { name: 'Payouts' })
    expect(within(section).getByText('$69.60')).toBeInTheDocument()
    expect(within(section).getByText('Next payout: Monday, 28 December 2026')).toBeInTheDocument()
    expect(within(section).getByText('Add the account where CamCare should send your money.')).toBeInTheDocument()

    await user.click(within(section).getByRole('button', { name: 'Add payout account' }))
    const dialog = await screen.findByRole('dialog', { name: 'Payout account' })
    await user.type(within(dialog).getByLabelText('Name on the account'), 'Sokha Chan')
    await user.type(within(dialog).getByLabelText('Account number'), '000 123 456')
    await user.click(within(dialog).getByRole('button', { name: 'Save account' }))

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    const put = calls.find((c) => c.key === 'PUT /api/v1/provider/payout-account')!
    expect(body(put.init)).toEqual({ type: 'bank', bankName: 'ABA', accountName: 'Sokha Chan', accountNumber: '000 123 456' })
    expect(within(section).getByText('ABA •••• 3456')).toBeInTheDocument()
  })

  it('shows money still held for the 7 days apart from what is ready', async () => {
    await renderApp('/provider/earnings', {
      'GET /api/v1/provider/earnings': () => ({ status: 200, body: emptyEarnings }),
      'GET /api/v1/provider/payouts': () => ({ status: 200, body: { ...noAccount, balances: [{ currency: 'USD', earned: 85.2, paidOut: 10, available: 40, clearing: 35.2, owed: 0 }] } }),
    })
    const section = await screen.findByRole('region', { name: 'Payouts' })
    expect(within(section).getByText('$40.00')).toBeInTheDocument()
    expect(within(section).getByText(/^\$35\.20 more from jobs finished in the last 7 days/)).toBeInTheDocument()
  })

  it('explains money paid out before a refund, and opens the older payouts', async () => {
    const user = userEvent.setup()
    const history = Array.from({ length: 8 }, (_, i) => ({ id: `p${i}`, amount: 10 + i, currency: 'USD', reference: `ABA ${i}`, paidAt: `2026-1${i < 4 ? 2 : 1}-0${(i % 4) + 1}T03:00:00Z` }))
    await renderApp('/provider/earnings', {
      'GET /api/v1/provider/earnings': () => ({ status: 200, body: emptyEarnings }),
      'GET /api/v1/provider/payouts': () => ({ status: 200, body: { ...noAccount, balances: [{ currency: 'USD', earned: 69.6, paidOut: 104.8, available: 0, clearing: 0, owed: 35.2 }], history } }),
    })
    const section = await screen.findByRole('region', { name: 'Payouts' })
    expect(within(section).getByText(/has paid you \$35\.20 more than you have earned/)).toBeInTheDocument()
    expect(within(section).queryByText('Reference ABA 7')).not.toBeInTheDocument()
    await user.click(within(section).getByRole('button', { name: 'Show all 8 payouts' }))
    expect(within(section).getByText('Reference ABA 7')).toBeInTheDocument()
    await user.click(within(section).getByRole('button', { name: 'Show fewer' }))
    expect(within(section).queryByText('Reference ABA 7')).not.toBeInTheDocument()
  })

  it('shows a refused account number next to the field', async () => {
    const user = userEvent.setup()
    await renderApp('/provider/earnings', {
      'GET /api/v1/provider/earnings': () => ({ status: 200, body: emptyEarnings }),
      'GET /api/v1/provider/payouts': () => ({ status: 200, body: noAccount }),
      'PUT /api/v1/provider/payout-account': () => ({ status: 422, body: { title: 'x', detail: 'Give the account or wallet number: 6 to 30 letters and digits.', code: 'payout.number' } }),
    })
    await user.click(await screen.findByRole('button', { name: 'Add payout account' }))
    const dialog = await screen.findByRole('dialog', { name: 'Payout account' })
    await user.type(within(dialog).getByLabelText('Name on the account'), 'Sokha Chan')
    await user.type(within(dialog).getByLabelText('Account number'), '12')
    await user.click(within(dialog).getByRole('button', { name: 'Save account' }))
    expect(await within(dialog).findByText('Give the account or wallet number: 6 to 30 letters and digits.')).toBeInTheDocument()
    expect(within(dialog).getByLabelText('Account number')).toHaveAttribute('aria-invalid', 'true')
  })
})

describe('provider booking with a reported problem', () => {
  const booking: Booking = {
    id: 'b9', code: 'CC-1009', status: 'disputed', bookingType: 'fixed_price', serviceId: 's', customerId: 'c', providerId: 'p1',
    addressLine: 'Street 63', addressDistrict: 'Chamkar Mon', latitude: null, longitude: null, problemDescription: null, scheduledStart: '2026-12-20T02:00:00Z', scheduledEnd: '2026-12-20T04:00:00Z',
    total: 40, currency: 'USD', commissionAmount: 4.8, providerEarnings: 35.2, cancelReason: null, createdAt: '2026-12-18T00:00:00Z', statusChangedAt: '2026-12-20T05:00:00Z',
    serviceTitle: 'Deep clean', otherPartyName: 'Srey Pov', quotationStatus: null,
  }
  const open: BookingMoney = {
    paidAmount: 40, currency: 'USD', heldByCamCare: true, cancellation: null, canReport: false, refunds: [],
    dispute: { id: 'd1', reason: 'The cleaner left after 30 minutes and the kitchen is not done.', isOpen: true, decision: null, refundAmount: null, providerResponse: null, adminNote: null, createdAt: '2026-12-20T05:00:00Z', decidedAt: null },
  }

  it('shows the customer’s report and sends the provider’s answer once', async () => {
    const user = userEvent.setup()
    const answered = { ...open, dispute: { ...open.dispute!, providerResponse: 'The customer asked me to stop; I can come back tomorrow.' } }
    const { calls } = await renderApp('/provider/bookings/b9', {
      'GET /api/v1/bookings/b9': () => ({ status: 200, body: booking }),
      'GET /api/v1/bookings/b9/money': () => ({ status: 200, body: open }),
      'POST /api/v1/bookings/b9/report/response': () => ({ status: 200, body: answered }),
    })
    expect(await screen.findByText('The cleaner left after 30 minutes and the kitchen is not done.')).toBeInTheDocument()
    expect(screen.getByText('CamCare holds the payment until this is decided.')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Send my answer' }))
    expect(screen.getByText('Write at least 10 characters.')).toBeInTheDocument()
    await user.type(screen.getByLabelText('Your side of what happened'), 'The customer asked me to stop; I can come back tomorrow.')
    await user.click(screen.getByRole('button', { name: 'Send my answer' }))

    expect(await screen.findByText('Your answer')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Send my answer' })).not.toBeInTheDocument()
    expect(body(calls.find((c) => c.key === 'POST /api/v1/bookings/b9/report/response')!.init)).toEqual({ response: 'The customer asked me to stop; I can come back tomorrow.' })
  })

  const paid: Booking = { ...booking, status: 'paid', scheduledStart: '2099-12-20T02:00:00Z', scheduledEnd: '2099-12-20T04:00:00Z' }
  const choices: BookingMoney = {
    ...open, dispute: null,
    problemOptions: [
      { kind: 'cant_do', allowed: true, refund: 40, providerKeeps: 0, from: null },
      { kind: 'cant_repair', allowed: false, refund: 40, providerKeeps: 0, from: '2099-12-20T01:00:00Z' },
      { kind: 'customer_absent', allowed: false, refund: 32, providerKeeps: 8, from: '2099-12-20T02:00:00Z' },
    ],
  }

  it('has no cancel button on a paid job: the provider reports, and sees what each choice costs', async () => {
    const user = userEvent.setup()
    const { calls } = await renderApp('/provider/bookings/b9', {
      'GET /api/v1/bookings/b9': () => ({ status: 200, body: paid }),
      'GET /api/v1/bookings/b9/money': () => ({ status: 200, body: choices }),
      'POST /api/v1/bookings/b9/problem': () => ({ status: 200, body: { ...choices, problemOptions: null, marked: true } }),
    })
    await user.click(await screen.findByRole('button', { name: 'Report a problem' }))
    expect(screen.queryByRole('button', { name: 'Cancel booking' })).not.toBeInTheDocument()
    const dialog = await screen.findByRole('dialog', { name: 'Report a problem' })
    expect(within(dialog).getByText('Srey Pov gets all $40.00 back now. This is 1 mark on your record.')).toBeInTheDocument()
    expect(within(dialog).getByText('From 8:00 AM, one hour before the job, when you are there.')).toBeInTheDocument()
    expect(within(dialog).getByRole('radio', { name: /It can't be repaired/ })).toBeDisabled()

    await user.click(within(dialog).getByRole('button', { name: 'Send report' }))
    expect(within(dialog).getByText('Choose what the problem is.')).toBeInTheDocument()
    await user.click(within(dialog).getByRole('radio', { name: /I can't do this job/ }))
    await user.click(within(dialog).getByRole('button', { name: 'Give the money back' }))
    expect(within(dialog).getByText('Write at least 10 characters.')).toBeInTheDocument()
    expect(calls.some((c) => c.key === 'POST /api/v1/bookings/b9/problem')).toBe(false)
    await user.type(within(dialog).getByLabelText('What happened?'), 'My motorbike broke down')
    await user.click(within(dialog).getByRole('button', { name: 'Give the money back' }))

    expect(await screen.findByText('Job closed. Srey Pov gets the money back.')).toBeInTheDocument()
    expect(screen.getByText(/^This job is on your record/)).toBeInTheDocument()
    const form = calls.find((c) => c.key === 'POST /api/v1/bookings/b9/problem')!.init.body as FormData
    expect([form.get('kind'), form.get('text'), form.get('photo')]).toEqual(['cant_do', 'My motorbike broke down', null])
  })

  it('needs a photo when the customer will be asked', async () => {
    const user = userEvent.setup()
    const { calls } = await renderApp('/provider/bookings/b9', {
      'GET /api/v1/bookings/b9': () => ({ status: 200, body: { ...paid, status: 'in_progress' } }),
      'GET /api/v1/bookings/b9/extra-work': () => ({ status: 200, body: { items: [], left: 3, commissionRate: 12 } }),
      'GET /api/v1/bookings/b9/money': () => ({ status: 200, body: { ...choices, problemOptions: choices.problemOptions!.map((o) => ({ ...o, allowed: true, from: null })) } }),
    })
    await user.click(await screen.findByRole('button', { name: 'Report a problem' }))
    const dialog = await screen.findByRole('dialog', { name: 'Report a problem' })
    expect(within(dialog).queryByRole('button', { name: 'Add a photo' })).not.toBeInTheDocument()
    await user.click(within(dialog).getByRole('radio', { name: /The customer isn't home/ }))
    expect(within(dialog).getByText('You keep $8.00 (20%), if Srey Pov agrees.')).toBeInTheDocument()
    await user.type(within(dialog).getByLabelText('What happened?'), 'Nobody opens the door')
    await user.click(within(dialog).getByRole('button', { name: 'Send report' }))
    expect(within(dialog).getByText('Add a photo first.')).toBeInTheDocument()
    expect(within(dialog).getByRole('button', { name: 'Add a photo' })).toBeInTheDocument()
    expect(calls.some((c) => c.key === 'POST /api/v1/bookings/b9/problem')).toBe(false)
  })

  const mine = { ...open.dispute!, kind: 'cant_repair' as const, reason: 'The compressor is broken.', answerBy: '2099-12-21T02:00:00Z', customerAgreed: null, customerResponse: null, fault: null, providerPhotoUrl: 'https://files.test/p.jpg', customerPhotoUrl: null }

  it.each([
    [mine, /Srey Pov is asked if this is right, until .*9:00 AM/],
    [{ ...mine, customerAgreed: false, customerResponse: 'He never opened it.' }, 'CamCare reads both sides and decides. You both get the answer at once.'],
    [{ ...mine, isOpen: false, customerAgreed: true, fault: 'nobody' as const, refundAmount: 40 }, 'Srey Pov agrees and gets $40.00 back. No mark for you.'],
    [{ ...mine, isOpen: false, customerAgreed: false, customerResponse: 'I was home.', fault: 'customer' as const, refundAmount: 32 }, 'CamCare decided: you keep $8.00; Srey Pov gets $32.00 back.'],
  ])('shows the provider how their own report stands (%#)', async (dispute, text) => {
    await renderApp('/provider/bookings/b9', {
      'GET /api/v1/bookings/b9': () => ({ status: 200, body: { ...booking, status: dispute.isOpen ? 'disputed' : 'cancelled', cancelledByProvider: dispute.isOpen ? null : true } }),
      'GET /api/v1/bookings/b9/extra-work': () => ({ status: 200, body: { items: [], left: 3, commissionRate: 12 } }),
      'GET /api/v1/bookings/b9/money': () => ({ status: 200, body: { ...open, dispute } }),
    })
    expect(await screen.findByText(text)).toBeInTheDocument()
    expect(screen.getByRole('img', { name: 'Your photo' })).toHaveAttribute('src', 'https://files.test/p.jpg')
    expect(screen.queryByText(/You cancelled this booking/)).not.toBeInTheDocument()
    // It is their own report: there is no "your side" to send.
    expect(screen.queryByRole('button', { name: 'Send my answer' })).not.toBeInTheDocument()
  })
})

describe('admin refunds and payouts', () => {
  const queue: AdminMoney = {
    refunds: [{ id: 'r1', bookingId: 'b1', bookingCode: 'CC-1001', customerName: 'Srey Pov', customerPhone: '+85512800200', customerEmail: null, amount: 32, currency: 'USD', reason: 'Cancelled by the customer', paymentReference: 'demo-0001', createdAt: '2026-12-20T05:00:00Z',
      account: { bankName: 'ACLEDA', accountName: 'POV SREY', accountNumber: '999888777', updatedAt: '2026-12-20T06:00:00Z', khqr: null }, payKhqr: null }],
    disputes: [{ id: 'd1', bookingId: 'b4', bookingCode: 'CC-1004', serviceTitle: 'Deep clean', customerName: 'Srey Pov', providerName: 'Sparkle Cleaners', total: 40, currency: 'USD', reason: 'The kitchen is not done.', providerResponse: null, createdAt: '2026-12-20T05:00:00Z' }],
    payouts: [{ providerId: 'p1', businessName: 'Sparkle Cleaners', phone: '+85512800100', lastPaidAt: null, balances: [{ currency: 'USD', earned: 69.6, paidOut: 0, available: 69.6, clearing: 0, owed: 0 }],
      account: { id: 'a1', type: 'bank', bankName: 'ABA', accountName: 'Sparkle Cleaners', accountNumber: '000123456', updatedAt: '2026-12-20T00:00:00Z', khqr: null }, payKhqr: null }],
  }
  const admin = (routes: Parameters<typeof fakeApi>[0]) => renderApp('/admin/money', { 'GET /api/v1/admin/money': () => ({ status: 200, body: queue }), ...routes }, ['admin'], { email: 'admin@camcare.local', mfaEnabled: true })

  it('lists refunds to send, problems to decide and providers to pay, with the full account to send to', async () => {
    await admin({})
    const refunds = await screen.findByRole('region', { name: 'Refunds to send (1)' })
    expect(within(refunds).getByText('$32.00')).toBeInTheDocument()
    expect(within(refunds).getByText('Srey Pov')).toBeInTheDocument()
    expect(within(refunds).getByText('999888777')).toBeInTheDocument()
    const disputes = screen.getByRole('region', { name: 'Problems to decide (1)' })
    expect(within(disputes).getByText('The kitchen is not done.')).toBeInTheDocument()
    expect(within(disputes).getByText('No answer yet.')).toBeInTheDocument()
    const payouts = screen.getByRole('region', { name: 'Payouts this week (1)' })
    expect(within(payouts).getByText('000123456')).toBeInTheDocument()
    expect(within(payouts).getByText('$69.60')).toBeInTheDocument()
  })

  it('says when the customer has not given a refund account yet', async () => {
    await admin({ 'GET /api/v1/admin/money': () => ({ status: 200, body: { ...queue, refunds: [{ ...queue.refunds[0], account: null }] } }) })
    const refunds = await screen.findByRole('region', { name: 'Refunds to send (1)' })
    expect(within(refunds).getByText(/No refund account yet/)).toBeInTheDocument()
    expect(within(refunds).getByRole('link', { name: '012 800 200' })).toHaveAttribute('href', 'tel:+85512800200')
    expect(within(refunds).queryByText(/Test payment/)).not.toBeInTheDocument()
    // Nothing to mark as sent until there is somewhere to send it, or the admin says it went another way.
    expect(within(refunds).queryByRole('button', { name: 'Mark as sent' })).not.toBeInTheDocument()
    await userEvent.click(within(refunds).getByRole('button', { name: 'I already sent it another way' }))
    expect(within(refunds).getByRole('button', { name: 'Mark as sent' })).toBeInTheDocument()
  })

  it('warns that a simulated payment has no real money to send back', async () => {
    await admin({ 'GET /api/v1/admin/money': () => ({ status: 200, body: { ...queue, refunds: [{ ...queue.refunds[0], paymentReference: 'sim-0123456789ab' }] } }) })
    expect(await screen.findByText(/no real money was received/)).toBeInTheDocument()
  })

  const plain = '00020101021129200016srey_pov@example5802KH5908SREY POV6304ABCD'

  it('shows a KHQR with the refund amount already inside, and the plain one if a bank app refuses it', async () => {
    const user = userEvent.setup()
    const refund = { ...queue.refunds[0], account: { ...queue.refunds[0].account!, khqr: plain }, payKhqr: plain.replace('5802', '540532.005802') }
    await admin({ 'GET /api/v1/admin/money': () => ({ status: 200, body: { ...queue, refunds: [refund, { ...queue.refunds[0], id: 'r2' }] } }) })
    const refunds = await screen.findByRole('region', { name: 'Refunds to send (2)' })
    const drawn = () => within(refunds).getByRole('img', { name: 'KHQR of POV SREY' }).innerHTML
    const withAmount = drawn()
    expect(within(refunds).getByText('32.00')).toBeInTheDocument()
    expect(within(refunds).getByText('The amount, $32.00, is already filled in. Check it and send.')).toBeInTheDocument()
    await user.click(within(refunds).getByRole('button', { name: 'Not working? Show the code without an amount' }))
    expect(within(refunds).queryByText('32.00')).not.toBeInTheDocument()
    expect(within(refunds).getByText('Enter exactly $32.00 and send it.')).toBeInTheDocument()
    expect(drawn()).not.toBe(withAmount)
  })

  it('hides the payout KHQR when another amount is typed, because the code holds the full one', async () => {
    const user = userEvent.setup()
    await admin({ 'GET /api/v1/admin/money': () => ({ status: 200, body: { ...queue, payouts: [{ ...queue.payouts[0], payKhqr: plain }] } }) })
    const payouts = await screen.findByRole('region', { name: 'Payouts this week (1)' })
    expect(within(payouts).getByRole('img', { name: 'KHQR of Sparkle Cleaners' })).toBeInTheDocument()
    await user.type(within(payouts).getByLabelText('Amount (USD)'), '{Backspace}{Backspace}{Backspace}')
    expect(within(payouts).queryByRole('img', { name: 'KHQR of Sparkle Cleaners' })).not.toBeInTheDocument()
    expect(within(payouts).getByText(/made for the full \$69\.60/)).toBeInTheDocument()
  })

  it('marks a refund sent with its reference', async () => {
    const user = userEvent.setup()
    const { calls } = await admin({ 'POST /api/v1/admin/refunds/r1/sent': () => ({ status: 200, body: { ...queue, refunds: [] } }) })
    const refunds = await screen.findByRole('region', { name: 'Refunds to send (1)' })
    await user.type(within(refunds).getByLabelText('Refund transfer reference'), 'ABA 1234567')
    await user.click(within(refunds).getByRole('button', { name: 'Mark as sent' }))
    expect(await screen.findByText('No refunds waiting.')).toBeInTheDocument()
    expect(body(calls.find((c) => c.key === 'POST /api/v1/admin/refunds/r1/sent')!.init)).toEqual({ reference: 'ABA 1234567' })
  })

  it('asks whose fault a provider’s report was, with both sides and the marks', async () => {
    const user = userEvent.setup()
    const reported = { ...queue.disputes[0], kind: 'cant_repair' as const, reason: 'The compressor is broken.', customerResponse: null, providerPhotoUrl: 'https://files.test/p.jpg', customerPhotoUrl: null, providerKeeps: 8, recentMarks: 2 }
    const { calls } = await admin({
      'GET /api/v1/admin/money': () => ({ status: 200, body: { ...queue, disputes: [reported] } }),
      'POST /api/v1/admin/disputes/d1/fault': () => ({ status: 200, body: { ...queue, disputes: [] } }),
    })
    const section = await screen.findByRole('region', { name: 'Problems to decide (1)' })
    expect(within(section).getByText('This provider has 2 other marks in the last 30 days.')).toBeInTheDocument()
    expect(within(section).getByText('No answer within 24 hours.')).toBeInTheDocument()
    expect(within(section).getByRole('img', { name: "The provider's photo" })).toBeInTheDocument()
    expect(within(section).getByRole('button', { name: 'Send the decision' })).toBeDisabled()
    expect(within(section).getByText('$32.00 back to the customer; the provider keeps $8.00.')).toBeInTheDocument()
    await user.click(within(section).getByRole('radio', { name: /The customer's/ }))
    await user.click(within(section).getByRole('button', { name: 'Send the decision' }))
    expect(await screen.findByText('No problems reported.')).toBeInTheDocument()
    expect(body(calls.find((c) => c.key === 'POST /api/v1/admin/disputes/d1/fault')!.init)).toEqual({ fault: 'customer', note: null })
  })

  it('asks what happened when the customer says nobody came, and can pay the provider after all', async () => {
    const user = userEvent.setup()
    const reported = { ...queue.disputes[0], kind: 'nobody_came' as const, reason: 'Nobody came.', providerResponse: 'I forgot to start it.', customerResponse: null, providerKeeps: 8, recentMarks: 0 }
    const { calls } = await admin({
      'GET /api/v1/admin/money': () => ({ status: 200, body: { ...queue, disputes: [reported] } }),
      'POST /api/v1/admin/disputes/d1/decision': () => ({ status: 200, body: { ...queue, disputes: [] } }),
    })
    const section = await screen.findByRole('region', { name: 'Problems to decide (1)' })
    expect(within(section).getByText('Nobody came.')).toBeInTheDocument()
    expect(within(section).getByText('I forgot to start it.')).toBeInTheDocument()
    expect(within(section).getByRole('radio', { name: /Nobody came.*2 marks/ })).toBeInTheDocument()
    await user.click(within(section).getByRole('radio', { name: /The job was done/ }))
    await user.click(within(section).getByRole('button', { name: 'Send the decision' }))
    expect(await screen.findByText('No problems reported.')).toBeInTheDocument()
    expect(body(calls.find((c) => c.key === 'POST /api/v1/admin/disputes/d1/decision')!.init)).toEqual({ decision: 'release', refundAmount: null, note: null, mark: false })
  })

  it('ticks a mark for a full refund, and the admin can leave it out', async () => {
    const user = userEvent.setup()
    const { calls } = await admin({ 'POST /api/v1/admin/disputes/d1/decision': () => ({ status: 200, body: { ...queue, disputes: [] } }) })
    const section = await screen.findByRole('region', { name: 'Problems to decide (1)' })
    const box = within(section).getByRole('checkbox', { name: /Also give the provider 1 mark/ })
    expect(box).toBeChecked()
    await user.click(box)
    await user.click(within(section).getByRole('button', { name: 'Refund everything' }))
    expect(await screen.findByText('No problems reported.')).toBeInTheDocument()
    expect(body(calls.find((c) => c.key === 'POST /api/v1/admin/disputes/d1/decision')!.init)).toEqual({ decision: 'refund', refundAmount: null, note: null, mark: false })
  })

  it('says when nobody reported a problem but nobody closed the job either, and ticks no mark for it', async () => {
    await admin({ 'GET /api/v1/admin/money': () => ({ status: 200, body: { ...queue, disputes: [{ ...queue.disputes[0], reason: 'Nobody said if this job was done, so CamCare checks it.', automatic: true }] } }) })
    const section = await screen.findByRole('region', { name: 'Problems to decide (1)' })
    expect(within(section).getByText('Nobody said if this job was done. Ask both sides, then decide.')).toBeInTheDocument()
    expect(within(section).getByText('Asked for 2 days, no answer.')).toBeInTheDocument()
    expect(within(section).getByRole('checkbox', { name: /Also give the provider 1 mark/ })).not.toBeChecked()
  })

  it('decides a part refund with an amount and a note', async () => {
    const user = userEvent.setup()
    const { calls } = await admin({ 'POST /api/v1/admin/disputes/d1/decision': () => ({ status: 200, body: { ...queue, disputes: [] } }) })
    const disputes = await screen.findByRole('region', { name: 'Problems to decide (1)' })
    await user.click(within(disputes).getByRole('radio', { name: /Part refund/ }))
    await user.type(within(disputes).getByLabelText('Refund amount (USD)'), '10')
    await user.type(within(disputes).getByLabelText('Note for both sides (optional)'), 'Half the kitchen was done.')
    await user.click(within(disputes).getByRole('button', { name: 'Refund this amount' }))
    expect(await screen.findByText('No problems reported.')).toBeInTheDocument()
    expect(body(calls.find((c) => c.key === 'POST /api/v1/admin/disputes/d1/decision')!.init))
      .toEqual({ decision: 'partial_refund', refundAmount: 10, note: 'Half the kitchen was done.', mark: false })
  })

  it('records a payout of what is owed, and shows a refused amount next to the field', async () => {
    const user = userEvent.setup()
    let tries = 0
    const { calls } = await admin({
      'POST /api/v1/admin/payouts': () => (++tries === 1
        ? { status: 422, body: { title: 'x', detail: 'The payout must be more than zero and at most the $69.60 available.', code: 'payout.amount' } }
        : { status: 200, body: { ...queue, payouts: [] } }),
    })
    const payouts = await screen.findByRole('region', { name: 'Payouts this week (1)' })
    const amount = within(payouts).getByLabelText('Amount (USD)')
    expect(amount).toHaveValue('69.60')
    await user.clear(amount); await user.type(amount, '70')
    await user.type(within(payouts).getByLabelText('Payout transfer reference'), 'ABA 20261221-01')
    await user.click(within(payouts).getByRole('button', { name: 'Record payout' }))
    expect(await within(payouts).findByText('The payout must be more than zero and at most the $69.60 available.')).toBeInTheDocument()
    await user.clear(amount); await user.type(amount, '69.6')
    await user.click(within(payouts).getByRole('button', { name: 'Record payout' }))
    expect(await screen.findByText('No provider is owed money right now.')).toBeInTheDocument()
    expect(body(calls.filter((c) => c.key === 'POST /api/v1/admin/payouts').at(-1)!.init)).toEqual({ providerId: 'p1', amount: 69.6, currency: 'USD', reference: 'ABA 20261221-01' })
  })
})
