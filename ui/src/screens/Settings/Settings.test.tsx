import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test } from 'vitest'
import { BridgeError } from '../../bridge'
import { tr } from '../../strings/tr'
import { fakeBridge } from '../../testing/fakeBridge'
import Settings from './Settings'

function setup(extra: Record<string, (p: unknown) => unknown> = {}, paths: string[] = ['C:\\Games', 'D:\\Keep']) {
  let list = [...paths]
  const fake = fakeBridge({
    'settings.get': () => ({ staleThresholdMonths: 6 }),
    'settings.set': () => ({}),
    'protection.list': () => ({ paths: list }),
    'protection.remove': (p) => {
      list = list.filter((x) => x !== (p as { path: string }).path)
      return {}
    },
    ...extra,
  })
  render(<Settings bridge={fake.bridge} />)
  return fake
}

// The group is on screen (disabled, nothing checked) before settings.get answers: wait for the loaded choice, not only
// for the group. Under load the answer can come after the group, so a bare findByRole('radiogroup') raced (flaky).
async function loadedStaleGroup() {
  const group = await screen.findByRole('radiogroup', { name: tr.settings.staleTitle })
  await within(group).findByRole('radio', { name: tr.settings.months(6), checked: true })
  return group
}

test('loads threshold and saves a new choice', async () => {
  const user = userEvent.setup()
  const fake = setup()
  const group = await loadedStaleGroup()
  expect(within(group).getByRole('radio', { name: tr.settings.months(6) })).toBeChecked()
  expect(within(group).getAllByRole('radio')).toHaveLength(4)

  await user.click(within(group).getByRole('radio', { name: tr.settings.months(12) }))
  expect(fake.calls).toContainEqual(['settings.set', { staleThresholdMonths: 12 }])
  expect(await screen.findByText(tr.settings.saved)).toBeInTheDocument()
  expect(within(group).getByRole('radio', { name: tr.settings.months(12) })).toBeChecked()
})

test('reverts the choice and shows the error when saving fails', async () => {
  const user = userEvent.setup()
  setup({ 'settings.set': () => new BridgeError('bad_request', 'x') })
  const group = await loadedStaleGroup()
  await user.click(within(group).getByRole('radio', { name: tr.settings.months(24) }))
  expect(await screen.findByRole('alert')).toHaveTextContent(tr.error.bad_request)
  expect(within(group).getByRole('radio', { name: tr.settings.months(6) })).toBeChecked()
  expect(screen.queryByText(tr.settings.saved)).not.toBeInTheDocument()
})

test('a stale failed save does not revert a newer successful choice', async () => {
  const user = userEvent.setup()
  let rejectFirst: (e: Error) => void = () => {}
  let n = 0
  const fake = setup({})
  fake.responses['settings.set'] = () => (++n === 1 ? new Promise((_, rej) => (rejectFirst = rej)) : {})
  const group = await loadedStaleGroup()
  await user.click(within(group).getByRole('radio', { name: tr.settings.months(3) }))
  await user.click(within(group).getByRole('radio', { name: tr.settings.months(12) }))
  expect(await screen.findByText(tr.settings.saved)).toBeInTheDocument()
  rejectFirst(new BridgeError('bad_request', 'x'))
  await new Promise((r) => setTimeout(r, 20))
  expect(within(group).getByRole('radio', { name: tr.settings.months(12) })).toBeChecked()
  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
})

test('lists protected paths and removes one', async () => {
  const user = userEvent.setup()
  const fake = setup()
  expect(await screen.findByText('C:\\Games')).toBeInTheDocument()
  expect(screen.getByText('D:\\Keep')).toBeInTheDocument()
  await user.click(screen.getByRole('button', { name: tr.settings.remove('C:\\Games') }))
  expect(fake.calls).toContainEqual(['protection.remove', { path: 'C:\\Games' }])
  await waitFor(() => expect(screen.queryByText('C:\\Games')).not.toBeInTheDocument())
  expect(screen.getByText('D:\\Keep')).toBeInTheDocument()
})

test('keeps the item and shows the error when removal fails', async () => {
  const user = userEvent.setup()
  setup({ 'protection.remove': () => new BridgeError('not_found', 'x') })
  await user.click(await screen.findByRole('button', { name: tr.settings.remove('C:\\Games') }))
  expect(await screen.findByRole('alert')).toHaveTextContent(tr.error.not_found)
  expect(screen.getByText('C:\\Games')).toBeInTheDocument()
})

test('empty protection list shows hint', async () => {
  setup({}, [])
  expect(await screen.findByText(tr.settings.protectionEmpty)).toBeInTheDocument()
})

test('renders page header title', async () => {
  setup()
  await screen.findByRole('radiogroup', { name: tr.settings.staleTitle })
  const h1 = screen.getByRole('heading', { level: 1, name: tr.settings.heading })
  expect(h1.closest('header.page-header')).not.toBeNull()
  expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1)
})
