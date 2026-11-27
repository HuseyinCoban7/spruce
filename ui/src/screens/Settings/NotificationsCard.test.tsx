import { act, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test } from 'vitest'
import { BridgeError } from '../../bridge'
import { tr } from '../../strings/tr'
import { fakeBridge } from '../../testing/fakeBridge'
import { NotificationsCard } from './NotificationsCard'

const SETTINGS = {
  staleThresholdMonths: 6,
  notifyGrowth: true,
  growthThresholdGb: 10,
  notifyLowSpace: true,
  lowSpaceThresholdGb: 50,
  notifyUnusedApps: false,
}

function setup(scheduleOn = true, extra: Record<string, (p: unknown) => unknown> = {}) {
  const fake = fakeBridge({
    'settings.get': () => SETTINGS,
    'settings.set': () => ({}),
    'notifications.test': () => ({ shown: true }),
    ...extra,
  })
  render(<NotificationsCard bridge={fake.bridge} scheduleOn={scheduleOn} />)
  return fake
}

test('toggle sends only that field', async () => {
  const user = userEvent.setup()
  const fake = setup()
  const sw = await screen.findByRole('switch', { name: tr.notifications.unusedApps })
  expect(sw).toHaveAttribute('aria-checked', 'false')
  expect(screen.getByRole('switch', { name: tr.notifications.growth })).toHaveAttribute('aria-checked', 'true')
  expect(screen.getByText(tr.notifications.unusedThreshold(6))).toBeInTheDocument()
  await user.click(sw)
  expect(fake.calls).toContainEqual(['settings.set', { notifyUnusedApps: true }])
  expect(sw).toHaveAttribute('aria-checked', 'true')
})

test('toggle reverts on error', async () => {
  const user = userEvent.setup()
  setup(true, { 'settings.set': () => new BridgeError('bad_request', 'x') })
  const sw = await screen.findByRole('switch', { name: tr.notifications.unusedApps })
  await user.click(sw)
  expect(await screen.findByRole('alert')).toHaveTextContent(tr.error.bad_request)
  expect(sw).toHaveAttribute('aria-checked', 'false')
})

test('threshold change sends growthThresholdGb', async () => {
  const user = userEvent.setup()
  const fake = setup()
  const g = await screen.findByRole('radiogroup', { name: tr.notifications.growth })
  expect(within(g).getByRole('radio', { name: '10 GB' })).toBeChecked()
  await user.click(within(g).getByRole('radio', { name: '20 GB' }))
  expect(fake.calls).toContainEqual(['settings.set', { growthThresholdGb: 20 }])
  const low = screen.getByRole('radiogroup', { name: tr.notifications.lowSpace })
  expect(within(low).getAllByRole('radio').map((r) => r.textContent)).toEqual(['25 GB', '50 GB', '100 GB'])
})

test('test button shows success / failure text', async () => {
  const user = userEvent.setup()
  const fake = setup()
  await user.click(await screen.findByRole('button', { name: tr.notifications.test }))
  expect(await screen.findByText(tr.notifications.testShown)).toBeInTheDocument()
  fake.responses['notifications.test'] = () => ({ shown: false })
  await user.click(screen.getByRole('button', { name: tr.notifications.test }))
  expect(await screen.findByText(tr.notifications.testNotShown)).toBeInTheDocument()
  expect(screen.queryByText(tr.notifications.testShown)).toBeNull()
})

test('dimmed note when schedule off', async () => {
  setup(false)
  expect(await screen.findByText(tr.notifications.needsSchedule)).toBeInTheDocument()
  expect(screen.getByRole('switch', { name: tr.notifications.growth })).toBeEnabled()
})

test('no note when schedule on', async () => {
  setup(true)
  await screen.findByRole('switch', { name: tr.notifications.growth })
  expect(screen.queryByText(tr.notifications.needsSchedule)).toBeNull()
})

test('a superseded failing save does not roll back or show an error when the newer one succeeds', async () => {
  const user = userEvent.setup()
  let rejectFirst!: (e: Error) => void
  let n = 0
  const fake = setup(true, {
    'settings.set': () => (++n === 1 ? new Promise((_, rej) => (rejectFirst = rej)) : {}),
  })
  // fakeBridge awaits non-Error values via Promise.resolve().then, so a returned promise is awaited too.
  const g = await screen.findByRole('radiogroup', { name: tr.notifications.growth })
  await user.click(within(g).getByRole('radio', { name: '20 GB' }))
  await user.click(within(g).getByRole('radio', { name: '50 GB' }))
  await act(async () => rejectFirst(new BridgeError('bad_request', 'x')))
  expect(fake.callsTo('settings.set')).toBe(2)
  expect(within(g).getByRole('radio', { name: '50 GB' })).toBeChecked()
  expect(screen.queryByRole('alert')).toBeNull()
})
