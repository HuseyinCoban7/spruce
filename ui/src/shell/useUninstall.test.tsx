import { act, renderHook, waitFor } from '@testing-library/react'
import { expect, test } from 'vitest'
import { BridgeError } from '../bridge'
import { DISCORD, LEFTOVERS } from '../screens/Apps/fixtures'
import { fakeBridge } from '../testing/fakeBridge'
import { useUninstall } from './useUninstall'

function setup(extra: Record<string, (p: unknown) => unknown> = {}) {
  const fake = fakeBridge({
    'apps.uninstall': () => ({ sessionId: 's1' }),
    'apps.leftovers': () => ({ items: LEFTOVERS, budgetBytes: 1000 }),
    'apps.cleanLeftovers': () => ({}),
    'apps.dismiss': () => ({}),
    ...extra,
  })
  const hook = renderHook(() => useUninstall(fake.bridge))
  return { fake, hook }
}

async function started(h: ReturnType<typeof setup>) {
  act(() => h.hook.result.current.begin(DISCORD))
  await act(() => h.hook.result.current.start(false))
}

test('uninstaller → verifying → scanning → removed loads leftovers', async () => {
  const h = setup()
  await started(h)
  expect(h.hook.result.current.state).toMatchObject({ phase: 'running', sessionId: 's1', step: 'Uninstaller' })
  expect(h.fake.calls).toContainEqual(['apps.uninstall', { id: 'discord', acknowledgedProtected: false }])
  act(() => h.fake.emit('uninstall.step', { sessionId: 's1', step: 'Verifying' }))
  expect(h.hook.result.current.state).toMatchObject({ step: 'Verifying' })
  act(() => h.fake.emit('uninstall.step', { sessionId: 's1', step: 'Scanning' }))
  expect(h.hook.result.current.state).toMatchObject({ step: 'Scanning' })
  act(() => h.fake.emit('uninstall.done', { sessionId: 's1', outcome: 'Removed', rebootPending: true }))
  await waitFor(() => expect(h.hook.result.current.state.phase).toBe('leftovers'))
  expect(h.fake.calls).toContainEqual(['apps.leftovers', { sessionId: 's1' }])
  expect(h.hook.result.current.state).toMatchObject({ name: 'Discord', budgetBytes: 1000, rebootPending: true })
})

test('still installed ends without asking for leftovers', async () => {
  const h = setup()
  await started(h)
  act(() => h.fake.emit('uninstall.done', { sessionId: 's1', outcome: 'StillInstalled', rebootPending: false }))
  expect(h.hook.result.current.state).toMatchObject({ phase: 'ended', outcome: 'StillInstalled' })
  expect(h.fake.callsTo('apps.leftovers')).toBe(0)
})

test('events that beat the reply are not lost', async () => {
  let release!: () => void
  const gate = new Promise<void>((r) => (release = r))
  const h = setup({ 'apps.uninstall': () => gate.then(() => ({ sessionId: 's1' })) })
  act(() => h.hook.result.current.begin(DISCORD))
  let pending!: Promise<void>
  act(() => {
    pending = h.hook.result.current.start(false)
  })
  act(() => h.fake.emit('uninstall.done', { sessionId: 's1', outcome: 'StillInstalled', rebootPending: false }))
  release()
  await act(() => pending)
  expect(h.hook.result.current.state).toMatchObject({ phase: 'ended', sessionId: 's1' })
})

test('rejected start returns to confirm', async () => {
  const h = setup({ 'apps.uninstall': () => new BridgeError('uninstall_busy', 'x') })
  act(() => h.hook.result.current.begin(DISCORD))
  await act(async () => {
    await expect(h.hook.result.current.start(false)).rejects.toThrow()
  })
  expect(h.hook.result.current.state).toMatchObject({ phase: 'confirm' })
})

test('clean is driven by events and a rejected clean returns to the list', async () => {
  const h = setup()
  await h.hook.result.current.openPending('s9', 'Zoom').catch(() => {})
  await waitFor(() => expect(h.hook.result.current.state.phase).toBe('leftovers'))
  await act(() => h.hook.result.current.clean(['f1'], true))
  expect(h.fake.calls).toContainEqual(['apps.cleanLeftovers', { sessionId: 's9', ids: ['f1'], personalConfirmed: true }])
  act(() => h.fake.emit('leftovers.progress', { done: 1, total: 1, name: 'Discord' }))
  expect(h.hook.result.current.state).toMatchObject({ phase: 'cleaning', done: 1, current: 'Discord' })
  const done = { recycledBytes: 5, cleaned: 1, backedUp: 0, skipped: [], kept: [] }
  act(() => h.fake.emit('leftovers.done', done))
  expect(h.hook.result.current.state).toMatchObject({ phase: 'result', result: done })
  act(() => h.hook.result.current.close())
  expect(h.hook.result.current.state.phase).toBe('idle')

  h.fake.responses['apps.cleanLeftovers'] = () => new BridgeError('clean_busy', 'x')
  await act(() => h.hook.result.current.openPending('s9', 'Zoom'))
  await act(async () => {
    await expect(h.hook.result.current.clean(['f1'], false)).rejects.toThrow()
  })
  expect(h.hook.result.current.state.phase).toBe('leftovers')
})

test('dismiss tells the host and goes idle; state survives while the hook lives', async () => {
  const h = setup()
  await act(() => h.hook.result.current.openPending('s2', 'Zoom'))
  expect(h.hook.result.current.state.phase).toBe('leftovers')
  await act(() => h.hook.result.current.dismiss())
  expect(h.fake.calls).toContainEqual(['apps.dismiss', { sessionId: 's2' }])
  expect(h.hook.result.current.state.phase).toBe('idle')
})

test('unreadable list after a verified removal is its own state, and retry loads it', async () => {
  let fail = true
  const h = setup({ 'apps.leftovers': () => (fail ? new BridgeError('internal', 'x') : { items: LEFTOVERS, budgetBytes: null }) })
  await started(h)
  act(() => h.fake.emit('uninstall.done', { sessionId: 's1', outcome: 'Removed', rebootPending: false }))
  await waitFor(() => expect(h.hook.result.current.state).toMatchObject({ phase: 'unreadable', name: 'Discord', sessionId: 's1' }))
  fail = false
  await act(() => h.hook.result.current.openPending('s1', 'Discord'))
  expect(h.hook.result.current.state.phase).toBe('leftovers')
})

test('a leftovers reply that arrives after the user moved on is ignored', async () => {
  let release!: () => void
  const gate = new Promise<void>((r) => (release = r))
  const h = setup({ 'apps.leftovers': () => gate.then(() => ({ items: LEFTOVERS, budgetBytes: null })) })
  let pending!: Promise<void>
  act(() => {
    pending = h.hook.result.current.openPending('s2', 'Zoom')
  })
  act(() => h.hook.result.current.begin(DISCORD))
  release()
  await act(() => pending)
  expect(h.hook.result.current.state.phase).toBe('confirm')
})

test('an error reply after leftovers.done does not undo the result', async () => {
  let reject!: () => void
  const gate = new Promise<void>((_, r) => (reject = () => r(new BridgeError('internal', 'x'))))
  const h = setup({ 'apps.cleanLeftovers': () => gate })
  await act(() => h.hook.result.current.openPending('s9', 'Zoom'))
  let pending!: Promise<void>
  act(() => {
    pending = h.hook.result.current.clean(['f1'], false)
  })
  const done = { recycledBytes: 5, cleaned: 1, backedUp: 0, skipped: [], kept: [] }
  act(() => h.fake.emit('leftovers.progress', { done: 1, total: 1, name: 'x' }))
  act(() => h.fake.emit('leftovers.done', done))
  reject()
  await act(() => pending) // resolves: the error is swallowed
  expect(h.hook.result.current.state).toMatchObject({ phase: 'result', result: done })
})

test('a rejected clean reloads the leftover list', async () => {
  const h = setup()
  await act(() => h.hook.result.current.openPending('s9', 'Zoom'))
  h.fake.responses['apps.cleanLeftovers'] = () => new BridgeError('stale', 'x')
  await act(async () => {
    await expect(h.hook.result.current.clean(['f1'], false)).rejects.toThrow()
  })
  expect(h.fake.callsTo('apps.leftovers')).toBe(2)
  expect(h.hook.result.current.state.phase).toBe('leftovers')
})
