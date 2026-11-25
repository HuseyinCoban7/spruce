import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { StrictMode } from 'react'
import { expect, test } from 'vitest'
import App from './App'
import { BridgeError } from './bridge'
import { tr } from './strings/tr'
import { fakeBridge } from './testing/fakeBridge'

const GB = 1024 ** 3
const INFO = { isElevated: true, volume: 'C:\\', freeBytes: 241.3 * GB, totalBytes: 952.5 * GB }
const DONE = { rootPath: 'C:\\', totalBytes: 690.3 * GB, elapsedMs: 78_900, scannerName: 'MFT', skippedCount: 0, fallbackReason: null }

function setup(extra: Record<string, (p: unknown) => unknown> = {}) {
  let starts = 0
  const fake = fakeBridge({
    'app.info': () => INFO,
    'scan.start': () => (++starts === 1 ? { started: true } : new BridgeError('scan_busy', 'busy')),
    'disk.children': () => new BridgeError('no_scan', 'no scan'),
    'suggestions.get': () => new BridgeError('no_scan', 'no scan'),
    'app.restartElevated': () => ({ accepted: true }),
    ...extra,
  })
  render(
    <StrictMode>
      <App bridge={fake.bridge} />
    </StrictMode>,
  )
  return fake
}

test('opens on suggestions with the scan running', async () => {
  const fake = setup()
  await screen.findByText('C: 711,2 GB / 952,5 GB')
  expect(screen.getByRole('button', { name: tr.nav.suggestions })).toHaveAttribute('aria-current', 'page')
  expect(fake.callsTo('scan.start')).toBe(1)

  act(() => fake.emit('scan.progress', { filesSeen: 12345, bytesSeen: 2 * GB, currentPath: 'C:\\Windows\\System32' }))
  const hero = screen.getByRole('region', { name: tr.suggestions.heroLabel })
  expect(within(hero).getByText(tr.scan.scanning)).toBeInTheDocument()
  expect(within(hero).getByText('2,0 GB')).toBeInTheDocument()
  expect(within(hero).getByText(tr.item.files(12345))).toBeInTheDocument()
  expect(within(hero).getByText('C:\\Windows\\System32')).toBeInTheDocument()
})

test('switching to disk map while scanning does not start another scan', async () => {
  const user = userEvent.setup()
  const fake = setup()
  await screen.findByText('C: 711,2 GB / 952,5 GB')
  await user.click(screen.getByRole('button', { name: tr.nav.diskMap }))
  expect(screen.getByRole('button', { name: tr.nav.diskMap })).toHaveAttribute('aria-current', 'page')
  expect(await screen.findByRole('heading', { name: tr.diskMap.heading })).toBeInTheDocument()

  await user.click(screen.getByRole('button', { name: tr.nav.suggestions }))
  await user.click(screen.getByRole('button', { name: tr.nav.settings }))
  expect(screen.getByRole('heading', { name: tr.settings.heading })).toBeInTheDocument()
  await act(async () => {})
  expect(fake.callsTo('scan.start')).toBe(1)
})

test('after the scan the home screen shows the suggestions with the scan summary', async () => {
  const fake = setup({
    'suggestions.get': () => ({ computing: false, generation: 1, recycleBin: { bytes: 0, count: 0 }, items: [] }),
  })
  await screen.findByText('C: 711,2 GB / 952,5 GB')
  act(() => {
    fake.emit('suggestions.ready', { generation: 1 })
    fake.emit('scan.done', { ...DONE, skippedCount: 1234, fallbackReason: 'MFT okunamadı' })
  })

  expect(await screen.findByText(tr.suggestions.safeLabel)).toBeInTheDocument()
  const hero = screen.getByRole('region', { name: tr.suggestions.heroLabel })
  expect(within(hero).getByText('0 B')).toBeInTheDocument()
  expect(within(hero).getByText(tr.suggestions.scanMeta(78.9, tr.scan.scanner('MFT')))).toBeInTheDocument()
  expect(within(hero).getByRole('button', { name: tr.suggestions.cleanSelected })).toBeDisabled()
  expect(screen.getByText(tr.scan.skipped(1234))).toBeInTheDocument()
  expect(screen.getByText(tr.scan.fallbackReason('MFT okunamadı'))).toBeInTheDocument()
  expect(fake.callsTo('suggestions.get')).toBeGreaterThanOrEqual(2)
})

test('a failed scan shows the message and Tekrar dene restarts it', async () => {
  const user = userEvent.setup()
  const fake = setup()
  await screen.findByText('C: 711,2 GB / 952,5 GB')
  fake.responses['scan.start'] = () => ({ started: true })
  act(() => fake.emit('scan.failed', { message: 'disk okunamadı' }))

  expect(screen.getByText(tr.scan.failed('disk okunamadı'))).toBeInTheDocument()
  await user.click(screen.getByRole('button', { name: tr.suggestions.retry }))
  await waitFor(() => expect(fake.callsTo('scan.start')).toBe(2))
  const hero = screen.getByRole('region', { name: tr.suggestions.heroLabel })
  expect(within(hero).getByText(tr.scan.scanning)).toBeInTheDocument()
  expect(screen.getByRole('status')).toHaveTextContent(tr.scan.scanning)
})

test('elevate button in the sidebar asks the host to restart as administrator', async () => {
  const user = userEvent.setup()
  const fake = setup({ 'app.info': () => ({ ...INFO, isElevated: false }) })
  await user.click(await screen.findByRole('button', { name: tr.shell.elevate }))
  await waitFor(() => expect(fake.callsTo('app.restartElevated')).toBe(1))
})
