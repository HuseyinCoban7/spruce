import { act, renderHook, waitFor } from '@testing-library/react'
import { StrictMode, type ReactNode } from 'react'
import { expect, test } from 'vitest'
import { BridgeError, type Bridge } from '../bridge'
import { tr } from '../strings/tr'
import { fakeBridge } from '../testing/fakeBridge'
import { useScan } from './useScan'

const DONE = { rootPath: 'C:\\', totalBytes: 2048, elapsedMs: 78_900, scannerName: 'MFT', skippedCount: 0, fallbackReason: null }
const strict = ({ children }: { children: ReactNode }) => <StrictMode>{children}</StrictMode>

test('starts a scan once on mount and ignores scan_busy', async () => {
  let starts = 0
  const fake = fakeBridge({
    'scan.start': () => (++starts === 1 ? { started: true } : new BridgeError('scan_busy', 'busy')),
  })
  const { result } = renderHook(() => useScan(fake.bridge), { wrapper: strict })

  await waitFor(() => expect(fake.callsTo('scan.start')).toBe(1))
  expect(result.current.state.phase).toBe('scanning')

  // A second start while the host is still scanning answers scan_busy: no error, still scanning.
  act(() => result.current.start())
  await waitFor(() => expect(fake.callsTo('scan.start')).toBe(2))
  await act(async () => {})
  expect(fake.callsTo('scan.start')).toBeLessThanOrEqual(2)
  expect(result.current.state.phase).toBe('scanning')
  expect(result.current.state.error).toBeUndefined()
})

test('progress and done events update state', async () => {
  const fake = fakeBridge({ 'scan.start': () => ({ started: true }) })
  const { result } = renderHook(() => useScan(fake.bridge))
  await waitFor(() => expect(fake.callsTo('scan.start')).toBe(1))

  act(() => fake.emit('scan.progress', { filesSeen: 1200, bytesSeen: 4096, currentPath: 'C:\\Users' }))
  expect(result.current.state).toMatchObject({ phase: 'scanning', filesSeen: 1200, bytesSeen: 4096, currentPath: 'C:\\Users' })

  act(() => fake.emit('scan.fallback', { reason: 'access denied' }))
  expect(result.current.state).toMatchObject({ phase: 'scanning', filesSeen: 0, bytesSeen: 0, fallback: 'access denied' })

  act(() => fake.emit('scan.done', DONE))
  expect(result.current.state.phase).toBe('done')
  expect(result.current.state.done).toEqual(DONE)
})

test('scan.failed and other start errors move to failed; start() retries', async () => {
  let fail = true
  const fake = fakeBridge({ 'scan.start': () => (fail ? new BridgeError('internal', 'boom') : { started: true }) })
  const { result } = renderHook(() => useScan(fake.bridge))
  await waitFor(() => expect(result.current.state.phase).toBe('failed'))
  expect(result.current.state.error).toBeTruthy()

  fail = false
  act(() => result.current.start())
  expect(result.current.state.phase).toBe('scanning')
  await waitFor(() => expect(fake.callsTo('scan.start')).toBe(2))

  act(() => fake.emit('scan.failed', { message: 'disk gone' }))
  expect(result.current.state).toMatchObject({ phase: 'failed', error: 'disk gone' })
})

test('subscribes before starting and unsubscribes on unmount', async () => {
  const seen: number[] = []
  const fake = fakeBridge({ 'scan.start': () => ({ started: true }) })
  const bridge: Bridge = {
    ...fake.bridge,
    call: <T,>(method: string, params?: object) => {
      // Listener count at the moment scan.start is posted, not when it resolves.
      if (method === 'scan.start') seen.push(fake.listenerCount('scan.done'))
      return fake.bridge.call<T>(method, params)
    },
  }
  const { unmount } = renderHook(() => useScan(bridge), { wrapper: strict })
  await waitFor(() => expect(seen).toEqual([1]))
  unmount()
  for (const e of ['scan.progress', 'scan.fallback', 'scan.done', 'scan.failed', 'scan.cancelled']) expect(fake.listenerCount(e)).toBe(0)
})

test('a scan refused because a clean is running fails with that reason, so it can be retried', async () => {
  const fake = fakeBridge({ 'scan.start': () => new BridgeError('clean_busy', 'busy') })
  const { result } = renderHook(() => useScan(fake.bridge))
  await waitFor(() => expect(result.current.state).toMatchObject({ phase: 'failed', error: tr.error.clean_busy }))
})

test('cancel asks the host to stop; without an earlier result the scan ends as cancelled', async () => {
  const fake = fakeBridge({ 'scan.start': () => ({ started: true }), 'scan.cancel': () => ({ cancelled: true }) })
  const { result } = renderHook(() => useScan(fake.bridge))
  await waitFor(() => expect(fake.callsTo('scan.start')).toBe(1))
  act(() => result.current.cancel())
  expect(fake.callsTo('scan.cancel')).toBe(1)
  expect(result.current.state.phase).toBe('scanning') // until the host says it stopped

  act(() => fake.emit('scan.cancelled', {}))
  expect(result.current.state.phase).toBe('cancelled')
})

test('a cancelled rescan goes back to the last finished scan', async () => {
  const fake = fakeBridge({ 'scan.start': () => ({ started: true }) })
  const { result } = renderHook(() => useScan(fake.bridge))
  await waitFor(() => expect(fake.callsTo('scan.start')).toBe(1))
  act(() => fake.emit('scan.done', DONE))
  act(() => result.current.start())
  expect(result.current.state.phase).toBe('scanning')
  act(() => fake.emit('scan.cancelled', {}))
  expect(result.current.state).toMatchObject({ phase: 'done', done: DONE })
  await act(async () => {})
})
