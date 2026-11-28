import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test, vi } from 'vitest'
import { formatBytes } from '../../format'
import { tr } from '../../strings/tr'
import { fakeBridge } from '../../testing/fakeBridge'
import { EMPTY_VIEW, GROWN_VIEW, SHRUNK_VIEW } from './fixtures'
import { History } from './History'
import type { HistoryView, Period } from './types'

const GB = 1024 ** 3

function setup(view: HistoryView | ((p: { period: Period }) => unknown) = GROWN_VIEW) {
  const onOpenFolder = vi.fn()
  const fake = fakeBridge({ 'history.get': typeof view === 'function' ? view : () => view })
  render(<History bridge={fake.bridge} onOpenFolder={onOpenFolder} />)
  return { fake, onOpenFolder }
}

test('shows empty state when there are no points', async () => {
  setup(EMPTY_VIEW)
  expect(await screen.findByText(tr.history.empty)).toBeInTheDocument()
  expect(screen.queryByText(tr.history.emptyPeriod)).toBeNull()
  expect(screen.queryByText(tr.history.growthTitle)).toBeNull()
})

test('period with no points but older records shows the period message', async () => {
  setup({ ...EMPTY_VIEW, usedBytes: 400 * GB, freeBytes: 100 * GB })
  expect(await screen.findByText(tr.history.emptyPeriod)).toBeInTheDocument()
  expect(screen.queryByText(tr.history.empty)).toBeNull()
  expect(screen.queryByText(tr.history.growthTitle)).toBeNull()
})

test('loads the 3 month period by default', async () => {
  const { fake } = setup()
  await screen.findByText(tr.history.growthTitle)
  expect(fake.calls[0]).toEqual(['history.get', { period: '3m' }])
  expect(screen.getByRole('radio', { name: tr.history.periods['3m'] })).toHaveAttribute('aria-checked', 'true')
})

test('shows single note', async () => {
  setup({ ...GROWN_VIEW, points: [GROWN_VIEW.points[0]], changeBytes: null, growth: [], note: 'Single' })
  expect(await screen.findByText(tr.history.single)).toBeInTheDocument()
  expect(screen.queryByText(tr.history.noGrowth)).toBeNull()
})

test('shows noComparable note and no rows', async () => {
  setup({ ...GROWN_VIEW, growth: [], note: 'NoComparable' })
  expect(await screen.findByText(tr.history.noComparable)).toBeInTheDocument()
  expect(screen.queryByRole('button', { name: /C:\\/ })).toBeNull()
})

test('shows noGrowth when None and rows empty', async () => {
  setup({ ...GROWN_VIEW, growth: [] })
  expect(await screen.findByText(tr.history.noGrowth)).toBeInTheDocument()
})

test('renders cards with change sign and class (grow / shrink)', async () => {
  setup(GROWN_VIEW)
  const used = await screen.findByText(formatBytes(450 * GB))
  expect(used.closest('.hist-card')).toHaveTextContent(tr.history.used)
  const change = screen.getByText('+' + formatBytes(30 * GB))
  expect(change).toHaveClass('grow')
  expect(change.closest('.hist-card')).toHaveTextContent(tr.history.change('3m'))
  const free = screen.getByText(formatBytes(50 * GB))
  expect(free.closest('.hist-card')).toHaveTextContent(tr.history.free)
  expect(free.closest('.hist-card')).toHaveTextContent(tr.history.threshold(10))
})

test('shrinking change shows a minus sign and the shrink class', async () => {
  setup(SHRUNK_VIEW)
  const change = await screen.findByText('−' + formatBytes(5 * GB))
  expect(change).toHaveClass('shrink')
})

test('changing period calls history.get with period and ignores stale reply', async () => {
  const user = userEvent.setup()
  let release!: (v: HistoryView) => void
  const slow = new Promise<HistoryView>((r) => (release = r))
  const fresh: HistoryView = { ...GROWN_VIEW, usedBytes: 111 * GB }
  const { fake } = setup((p) => (p.period === '3m' ? slow : fresh))

  await user.click(screen.getByRole('radio', { name: tr.history.periods['1m'] }))
  expect(await screen.findByText(formatBytes(111 * GB))).toBeInTheDocument()
  expect(fake.calls.map((c) => c[1])).toEqual([{ period: '3m' }, { period: '1m' }])

  await act(async () => release({ ...GROWN_VIEW, usedBytes: 999 * GB }))
  expect(screen.getByText(formatBytes(111 * GB))).toBeInTheDocument()
  expect(screen.queryByText(formatBytes(999 * GB))).toBeNull()
})

test('period control is a radio group moved with arrow keys', async () => {
  const user = userEvent.setup()
  const { fake } = setup()
  await screen.findByText(tr.history.growthTitle)
  const group = screen.getByRole('radiogroup', { name: tr.history.periodLabel })
  const three = within(group).getByRole('radio', { name: tr.history.periods['3m'] })
  three.focus()
  await user.keyboard('{ArrowRight}')
  expect(within(group).getByRole('radio', { name: tr.history.periods['1y'] })).toHaveAttribute('aria-checked', 'true')
  await waitFor(() => expect(fake.calls.at(-1)).toEqual(['history.get', { period: '1y' }]))
})

test('reloads on history.updated', async () => {
  const { fake } = setup()
  await screen.findByText(tr.history.growthTitle)
  expect(fake.callsTo('history.get')).toBe(1)
  await act(async () => fake.emit('history.updated', {}))
  await waitFor(() => expect(fake.callsTo('history.get')).toBe(2))
  expect(fake.calls.at(-1)).toEqual(['history.get', { period: '3m' }])
})

test('clicking a growth row calls onOpenFolder with full path', async () => {
  const user = userEvent.setup()
  const { onOpenFolder } = setup()
  const row = await screen.findByRole('button', { name: /C:\\Games/ })
  expect(row).toHaveTextContent('+' + formatBytes(4 * GB))
  await user.click(row)
  expect(onOpenFolder).toHaveBeenCalledWith('C:\\Games')
})

test('Enter on a focused row opens too', async () => {
  const user = userEvent.setup()
  const { onOpenFolder } = setup()
  const row = await screen.findByRole('button', { name: /AppData/ })
  row.focus()
  await user.keyboard('{Enter}')
  expect(onOpenFolder).toHaveBeenCalledWith('C:\\Users\\Ali\\AppData\\Local\\Temp')
})

test('shows what was compared under the rows', async () => {
  setup()
  const text = await screen.findByText(/karşılaştırıldı/)
  expect(text).toHaveTextContent(' ile ')
})

test('renders page header title with the period picker in its actions', async () => {
  setup()
  await screen.findByText(tr.history.growthTitle)
  const h1 = screen.getByRole('heading', { level: 1, name: tr.history.heading })
  const header = h1.closest('header.page-header')
  expect(header).not.toBeNull()
  expect(within(header as HTMLElement).getByRole('radiogroup', { name: tr.history.periodLabel })).toBeInTheDocument()
  expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1)
})
