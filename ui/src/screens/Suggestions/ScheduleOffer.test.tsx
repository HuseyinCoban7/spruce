import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test } from 'vitest'
import { BridgeError } from '../../bridge'
import { tr } from '../../strings/tr'
import { fakeBridge } from '../../testing/fakeBridge'
import { ScheduleOffer } from './ScheduleOffer'

const STATE = { state: 'Absent', frequency: null, lastRunUtc: null, pathMismatch: false, offerVisible: true, otherAccount: false }

function setup(extra: Record<string, (p: unknown) => unknown> = {}, state = STATE) {
  const fake = fakeBridge({
    'schedule.get': () => state,
    'schedule.set': () => ({}),
    'schedule.dismissOffer': () => ({}),
    ...extra,
  })
  render(<ScheduleOffer bridge={fake.bridge} />)
  return fake
}

test('hidden when offerVisible false', async () => {
  const fake = setup({}, { ...STATE, offerVisible: false })
  await screen.findByText((_, el) => el === document.body)
  await new Promise((r) => setTimeout(r, 0))
  expect(fake.callsTo('schedule.get')).toBe(1)
  expect(screen.queryByText(tr.schedule.offerTitle)).toBeNull()
})

test('Aç sets Weekly and hides card', async () => {
  const user = userEvent.setup()
  const fake = setup()
  expect(await screen.findByText(tr.schedule.offerTitle)).toBeInTheDocument()
  expect(screen.getByText(tr.schedule.offerBody)).toBeInTheDocument()
  await user.click(screen.getByRole('button', { name: tr.schedule.enable }))
  expect(fake.calls).toContainEqual(['schedule.set', { frequency: 'Weekly' }])
  expect(await screen.findByRole('status')).toHaveTextContent(tr.schedule.enabled)
  expect(screen.queryByText(tr.schedule.offerTitle)).toBeNull()
})

test('Şimdi değil dismisses', async () => {
  const user = userEvent.setup()
  const fake = setup()
  await user.click(await screen.findByRole('button', { name: tr.schedule.notNow }))
  expect(fake.callsTo('schedule.dismissOffer')).toBe(1)
  expect(screen.queryByText(tr.schedule.offerTitle)).toBeNull()
})

test('error keeps card and shows message', async () => {
  const user = userEvent.setup()
  setup({ 'schedule.set': () => new BridgeError('schedule_failed', 'x') })
  await user.click(await screen.findByRole('button', { name: tr.schedule.enable }))
  expect(await screen.findByRole('alert')).toHaveTextContent(tr.error.schedule_failed)
  expect(screen.getByText(tr.schedule.offerTitle)).toBeInTheDocument()
})
