import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import '@/i18n'
import { dayProblem, durationText, type Schedule, type Service } from '@/lib/setup'
import { fakeApi, sampleMe, tokens } from '@/test/fakeApi'
import { timesFor, typedTime } from '@/components/ui/time-select'
import { nextBlock, toBlocks, toWeek } from './HoursTab'
import { daysBetween, nextDay } from './TimeOffTab'

afterEach(() => vi.unstubAllGlobals())

// The map itself needs a real browser; here two buttons stand for taps on it.
vi.mock('./WorkAreaMap', () => ({
  default: ({ onMove }: { onMove: (p: { latitude: number; longitude: number }) => void }) => (
    <>
      <button onClick={() => onMove({ latitude: 11.578, longitude: 104.9 })}>map: Toul Kork</button>
      <button onClick={() => onMove({ latitude: 13.36, longitude: 103.86 })}>map: Siem Reap</button>
    </>
  ),
}))

const verified = { providerId: 'p1', status: 'verified', businessName: 'Sokha Cool Air', type: 'individual', bio: null, categoryIds: ['c-ac'], documents: [], decisionNote: null, submittedAt: null, verifiedAt: '2026-12-01T00:00:00Z' }
const categories = [
  { id: 'c-ac', name: 'AC repair and service', defaultBookingType: 'quote_based' },
  { id: 'c-clean', name: 'Home cleaning', defaultBookingType: 'fixed_price' },
]
const emptySchedule: Schedule = { workingHours: [], timeOff: [], districts: [], workArea: null, instantBooking: true }

function provider(services: Service[], schedule: Schedule, routes: Parameters<typeof fakeApi>[0] = {}) {
  return fakeApi({
    'POST /api/v1/auth/refresh': () => ({ status: 200, body: tokens }),
    'GET /api/v1/me': () => ({ status: 200, body: sampleMe(['customer', 'provider']) }),
    'GET /api/v1/provider/application': () => ({ status: 200, body: verified }),
    'GET /api/v1/categories': () => ({ status: 200, body: categories }),
    'GET /api/v1/provider/services': () => ({ status: 200, body: services }),
    'GET /api/v1/provider/schedule': () => ({ status: 200, body: schedule }),
    'GET /api/v1/bookings': () => ({ status: 200, body: { items: [], total: 0, page: 1, pageSize: 50 } }),
    ...routes,
  })
}

async function renderApp(path: string) {
  vi.resetModules()
  const { session } = await import('@/lib/session')
  const { router } = await import('@/router')
  const memory = createMemoryRouter(router.routes, { initialEntries: [path] })
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><RouterProvider router={memory} /></QueryClientProvider>)
  await session.restore()
  return memory
}

describe('setup rules', () => {
  it('checks working hours the way the backend does', () => {
    expect(dayProblem([{ start: '08:00', end: '12:00' }, { start: '13:00', end: '17:00' }])).toBeNull()
    expect(dayProblem([{ start: '12:00', end: '08:00' }])).toBe('order')
    expect(dayProblem([{ start: '08:00', end: '08:15' }])).toBe('short')
    expect(dayProblem([{ start: '08:00', end: '12:00' }, { start: '11:00', end: '14:00' }])).toBe('overlap')
    expect(dayProblem(Array.from({ length: 5 }, (_, i) => ({ start: `0${i}:00`, end: `0${i}:45` })))).toBe('many')
  })

  it('turns the week into the backend\'s blocks and back', () => {
    const blocks = [{ weekday: 'monday' as const, start: '08:00:00', end: '12:00:00' }, { weekday: 'monday' as const, start: '13:00:00', end: '17:00:00' }]
    expect(toWeek(blocks).monday).toEqual([{ start: '08:00', end: '12:00' }, { start: '13:00', end: '17:00' }])
    expect(toBlocks(toWeek(blocks))).toEqual(blocks)
  })

  it('counts days off and durations', () => {
    expect(nextDay('2026-12-31')).toBe('2027-01-01')
    expect(daysBetween('2026-12-20', '2026-12-22')).toBe(3)
    expect(durationText(150, { h: 'h', min: 'min' })).toBe('2 h 30 min')
    expect(durationText(60, { h: 'h', min: 'min' })).toBe('1 h')
  })
})

describe('services and hours', () => {
  it('shows what is left to set up on the overview', async () => {
    provider([], emptySchedule)
    await renderApp('/provider')
    expect(await screen.findByRole('heading', { name: 'Finish setting up' })).toBeInTheDocument()
    expect(screen.getByText('Add at least one service')).toBeInTheDocument()
  })

  it('switches instant booking off and on, saving at once', async () => {
    const clean: Service = { id: 's1', providerId: 'p1', categoryId: 'c-clean', title: 'Standard clean', titleEn: 'Standard clean', titleKm: null, description: null, bookingType: 'fixed_price', basePrice: 25, currency: 'USD', durationMinutes: 120, isActive: true }
    const { calls } = provider([clean], emptySchedule, {
      'PUT /api/v1/provider/schedule/instant-booking': (init) => ({ status: 200, body: { ...emptySchedule, instantBooking: JSON.parse(String(init.body)).enabled } }),
    })
    await renderApp('/provider/services')
    const toggle = await screen.findByRole('switch', { name: 'Instant booking' })
    expect(toggle).toBeChecked()
    await userEvent.click(toggle)
    expect(await screen.findByText(/You accept or decline every request first/)).toBeInTheDocument()
    await waitFor(() => expect(toggle).toBeEnabled())
    expect(toggle).not.toBeChecked()
    expect(JSON.parse(String(calls.find((c) => c.key.endsWith('instant-booking'))!.init.body))).toEqual({ enabled: false })
  })

  it('adds a fixed-price service in an approved category, after asking for a price', async () => {
    const { calls } = provider([], emptySchedule, {
      'POST /api/v1/provider/services': (init) => ({ status: 201, body: { id: 's1', providerId: 'p1', title: 'x', isActive: true, ...JSON.parse(String(init.body)) } }),
    })
    await renderApp('/provider/services')
    await userEvent.click((await screen.findAllByRole('button', { name: 'Add a service' }))[0])
    const dialog = await screen.findByRole('dialog')
    // Only the approved category is offered, and it starts as quote-based (the category's default).
    expect(within(within(dialog).getByLabelText('Category')).getAllByRole('option').map((o) => o.textContent)).toEqual(['AC repair and service'])
    expect(within(dialog).getByLabelText(/Price after a photo/)).toBeChecked()
    await userEvent.click(within(dialog).getByLabelText(/^Fixed price/))
    await userEvent.type(within(dialog).getByLabelText('Name in English'), 'AC cleaning, one unit')
    await userEvent.click(within(dialog).getByRole('button', { name: 'Save' }))
    expect(await within(dialog).findByText('Enter a price above 0.')).toBeInTheDocument()
    await userEvent.type(within(dialog).getByLabelText('Price'), '25')
    await userEvent.selectOptions(within(dialog).getByLabelText('How long the job takes'), '90')
    await userEvent.click(within(dialog).getByRole('button', { name: 'Save' }))
    await waitFor(() => expect(calls.some((c) => c.key === 'POST /api/v1/provider/services')).toBe(true))
    expect(JSON.parse(String(calls.find((c) => c.key === 'POST /api/v1/provider/services')!.init.body))).toEqual({
      categoryId: 'c-ac', titleEn: 'AC cleaning, one unit', titleKm: null, description: null,
      bookingType: 'fixed_price', basePrice: 25, currency: 'USD', durationMinutes: 90,
    })
  })

  it('refuses hours that end before they start, and offers half hours only', async () => {
    provider([], { ...emptySchedule, workingHours: [{ weekday: 'monday', start: '08:15:00', end: '17:00:00' }] }, {})
    await renderApp('/provider/services?tab=hours')
    const from = await screen.findByLabelText('Monday From')
    expect(from).toHaveTextContent('8:15 AM') // saved before: kept as it is
    await userEvent.click(from)
    await userEvent.click(screen.getByRole('option', { name: '5:30\u00a0PM' }))
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument()
    expect(screen.getByText('Each block must end after it starts.')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled()
    const to = screen.getByLabelText('Monday To')
    await userEvent.click(to)
    expect(screen.getAllByRole('option').map((o) => o.textContent)).toEqual(['5:00', '6:00', '6:30', '7:00', '7:30', '8:00', '8:30', '9:00', '9:30', '10:00', '10:30', '11:00', '11:30'].map((x) => `${x}\u00a0PM`))
    // Typing jumps to a time, Enter takes it.
    await userEvent.keyboard('8{Enter}')
    expect(to).toHaveTextContent('8:00 PM')
    const all = timesFor('08:00')
    const typed = (digits: string) => all[typedTime(all, digits)]
    expect(['8', '5', '830', '17', '12', '1030', '2'].map(typed)).toEqual(['08:00', '17:00', '08:30', '17:00', '12:00', '10:30', '14:00'])
    expect(typedTime(all, '29')).toBe(-1)
    expect(screen.getByRole('button', { name: 'Save' })).toBeEnabled()
    expect(nextBlock([{ start: '08:00', end: '12:30' }])).toEqual({ start: '12:30', end: '14:30' })
    expect(nextBlock([{ start: '08:00', end: '22:30' }])).toEqual({ start: '22:30', end: '23:30' })
    expect(nextBlock([{ start: '08:00', end: '23:30' }])).toBeNull()
  })

  it('saves the whole week of hours, with Monday copied to the other weekdays', async () => {
    const { calls } = provider([], { ...emptySchedule, workingHours: [{ weekday: 'monday', start: '08:00:00', end: '17:00:00' }] }, {
      'PUT /api/v1/provider/schedule/hours': (init) => ({ status: 200, body: { ...emptySchedule, workingHours: JSON.parse(String(init.body)).blocks } }),
    })
    await renderApp('/provider/services?tab=hours')
    await userEvent.click(await screen.findByRole('button', { name: 'Copy Monday to all weekdays' }))
    await userEvent.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findByText('Saved.')).toBeInTheDocument()
    const blocks = JSON.parse(String(calls.find((c) => c.key === 'PUT /api/v1/provider/schedule/hours')!.init.body)).blocks
    expect(blocks.map((b: { weekday: string }) => b.weekday)).toEqual(['monday', 'tuesday', 'wednesday', 'thursday', 'friday'])
    expect(blocks[0]).toEqual({ weekday: 'monday', start: '08:00:00', end: '17:00:00' })
  })

  it('sets a base on the map and how far the provider travels', async () => {
    const { calls } = provider([], { ...emptySchedule, districts: ['Daun Penh'] }, {
      'PUT /api/v1/provider/schedule/work-area': (init) => ({ status: 200, body: { ...emptySchedule, workArea: JSON.parse(String(init.body)) } }),
    })
    await renderApp('/provider/services?tab=areas')
    expect(await screen.findByText(/Customers find you by your districts now: Daun Penh/)).toBeInTheDocument()
    expect(screen.getByText('5 km')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled()
    await userEvent.click(await screen.findByRole('button', { name: 'map: Siem Reap' }))
    expect(screen.getByText(/outside Phnom Penh/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled()
    await userEvent.click(screen.getByRole('button', { name: 'map: Toul Kork' }))
    expect(screen.queryByText(/outside Phnom Penh/)).not.toBeInTheDocument()
    fireEvent.change(screen.getByLabelText('I travel up to'), { target: { value: '8' } })
    expect(screen.getByText('8 km')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findByText('Saved.')).toBeInTheDocument()
    expect(JSON.parse(String(calls.find((c) => c.key === 'PUT /api/v1/provider/schedule/work-area')!.init.body))).toEqual({ latitude: 11.578, longitude: 104.9, radiusKm: 8 })
  })

  it('adds whole days off in Cambodia time', async () => {
    const { calls } = provider([], emptySchedule, {
      'POST /api/v1/provider/schedule/time-off': (init) => ({ status: 200, body: { id: 't1', ...JSON.parse(String(init.body)) } }),
    })
    await renderApp('/provider/services?tab=timeOff')
    const from = await screen.findByLabelText('First day off')
    await userEvent.clear(from)
    await userEvent.type(from, '2030-04-13')
    const to = screen.getByLabelText('Last day off')
    await userEvent.clear(to)
    await userEvent.type(to, '2030-04-16')
    await userEvent.type(screen.getByLabelText('Note for yourself (optional)'), 'Khmer New Year')
    await userEvent.click(screen.getByRole('button', { name: 'Add days off' }))
    await waitFor(() => expect(calls.some((c) => c.key === 'POST /api/v1/provider/schedule/time-off')).toBe(true))
    expect(JSON.parse(String(calls.find((c) => c.key === 'POST /api/v1/provider/schedule/time-off')!.init.body))).toEqual({
      startsAt: '2030-04-13T00:00:00+07:00', endsAt: '2030-04-17T00:00:00+07:00', reason: 'Khmer New Year',
    })
    // The new entry shows straight away in the list.
    expect(await screen.findByRole('button', { name: /Remove days off from/ })).toBeInTheDocument()
    expect(screen.getByText('Khmer New Year')).toBeInTheDocument()
  })
})
