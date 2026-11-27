import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test, vi } from 'vitest'
import { BridgeError } from '../../bridge'
import { tr } from '../../strings/tr'
import { fakeBridge } from '../../testing/fakeBridge'
import { ScheduleCard } from './ScheduleCard'

const BASE = { state: 'Registered', frequency: 'Weekly', lastRunUtc: null, pathMismatch: false, offerVisible: false, otherAccount: false }

function setup(state: object = {}, extra: Record<string, (p: unknown) => unknown> = {}) {
  const onChange = vi.fn()
  const fake = fakeBridge({ 'schedule.get': () => ({ ...BASE, ...state }), 'schedule.set': () => ({}), ...extra })
  render(<ScheduleCard bridge={fake.bridge} onChange={onChange} />)
  return { fake, onChange }
}
const group = () => screen.findByRole('radiogroup', { name: tr.schedule.cardTitle })

test('shows current frequency', async () => {
  const { onChange } = setup({ lastRunUtc: '2026-11-20T10:00:00Z' })
  const g = await group()
  expect(within(g).getByRole('radio', { name: tr.schedule.frequency.Weekly })).toBeChecked()
  expect(within(g).getAllByRole('radio')).toHaveLength(4)
  expect(screen.getByText(tr.schedule.lastRun('2026-11-20T10:00:00Z'))).toBeInTheDocument()
  expect(onChange).toHaveBeenLastCalledWith(true)
})

test('never ran shows Henüz çalışmadı', async () => {
  setup()
  expect(await screen.findByText(tr.schedule.neverRan)).toBeInTheDocument()
})

test('absent shows Kapalı', async () => {
  const { onChange } = setup({ state: 'Absent', frequency: null })
  const g = await group()
  expect(within(g).getByRole('radio', { name: tr.schedule.frequency.Off })).toBeChecked()
  expect(onChange).toHaveBeenLastCalledWith(false)
})

test('changing frequency calls schedule.set and reverts on error', async () => {
  const user = userEvent.setup()
  const { fake } = setup()
  const g = await group()
  await user.click(within(g).getByRole('radio', { name: tr.schedule.frequency.Daily }))
  expect(fake.calls).toContainEqual(['schedule.set', { frequency: 'Daily' }])
  expect(within(g).getByRole('radio', { name: tr.schedule.frequency.Daily })).toBeChecked()

  fake.responses['schedule.set'] = () => new BridgeError('schedule_failed', 'x')
  await user.click(within(g).getByRole('radio', { name: tr.schedule.frequency.Monthly }))
  expect(await screen.findByRole('alert')).toHaveTextContent(tr.error.schedule_failed)
  expect(within(g).getByRole('radio', { name: tr.schedule.frequency.Daily })).toBeChecked()
})

test('path mismatch shows repair which re-sets same frequency', async () => {
  const user = userEvent.setup()
  const { fake } = setup({ pathMismatch: true })
  expect(await screen.findByText(tr.schedule.mismatch)).toBeInTheDocument()
  await user.click(screen.getByRole('button', { name: tr.schedule.repair }))
  expect(fake.calls).toContainEqual(['schedule.set', { frequency: 'Weekly' }])
  expect(screen.queryByText(tr.schedule.mismatch)).toBeNull()
})

test('other account disables', async () => {
  setup({ otherAccount: true })
  const g = await group()
  for (const r of within(g).getAllByRole('radio')) expect(r).toBeDisabled()
  expect(screen.getByText(tr.error.other_account)).toBeInTheDocument()
})

test('unknown disables with message', async () => {
  setup({ state: 'Unknown', frequency: null })
  const g = await group()
  for (const r of within(g).getAllByRole('radio')) expect(r).toBeDisabled()
  expect(screen.getByText(tr.schedule.unknown)).toBeInTheDocument()
})
