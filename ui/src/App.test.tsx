import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { StrictMode } from 'react'
import { expect, test } from 'vitest'
import App from './App'
import { BridgeError } from './bridge'
import { tr } from './strings/tr'
import { fakeBridge } from './testing/fakeBridge'

const GB = 1024 ** 3
const INFO = { isElevated: true, canElevate: true, volume: 'C:\\', freeBytes: 241.3 * GB, totalBytes: 952.5 * GB }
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

test('R34: unsafe environment disables the elevate button with the variable named', async () => {
  setup({ 'app.info': () => ({ ...INFO, isElevated: false, elevateBlocked: 'unsafeEnvironment', elevateBlockedVariable: 'CORECLR_ENABLE_PROFILING' }) })
  const btn = await screen.findByRole('button', { name: tr.shell.elevate })
  const text = 'Güvenlik nedeniyle yönetici modu açılamaz: ortamda CORECLR_ENABLE_PROFILING tanımlı.'
  expect(btn).toBeDisabled()
  expect(btn).toHaveAccessibleDescription(text)
  expect(tr.shell.elevateUnsafe('CORECLR_ENABLE_PROFILING')).toBe(text)
})

test('R34: a relaunch the host refuses shows the error and the reason from a fresh app.info', async () => {
  const user = userEvent.setup()
  let infos = 0
  const fake = setup({
    'app.info': () =>
      ++infos === 1 || infos === 2 // StrictMode runs the first effect twice
        ? { ...INFO, isElevated: false, elevateBlocked: null, elevateBlockedVariable: null }
        : { ...INFO, isElevated: false, elevateBlocked: 'unsafeEnvironment', elevateBlockedVariable: 'DOTNET_STARTUP_HOOKS' },
    'app.restartElevated': () => new BridgeError('elevate_unsafe_environment', 'set'),
  })
  await user.click(await screen.findByRole('button', { name: tr.shell.elevate }))
  expect(await screen.findByRole('alert')).toHaveTextContent(tr.error.elevate_unsafe_environment)
  await waitFor(() => expect(screen.getByRole('button', { name: tr.shell.elevate })).toBeDisabled())
  expect(screen.getByRole('button', { name: tr.shell.elevate })).toHaveAccessibleDescription(tr.shell.elevateUnsafe('DOTNET_STARTUP_HOOKS'))
  expect(fake.callsTo('app.restartElevated')).toBe(1)
})

const SET = {
  computing: false,
  generation: 1,
  recycleBin: { bytes: 0, count: 0 },
  items: [
    { id: 'g1-1', category: 'Leftovers', name: 'Postman', fullPath: 'C:\\Users\\u\\AppData\\Roaming\\Postman', sizeBytes: 5 * GB,
      lastUsedUtc: null, reason: 'NotInstalled', confidence: 'Certain', defaultSelected: true, isPersonal: false,
      tooLargeForRecycleBin: false, requiresAdmin: false, sizeUnknown: false },
    { id: 'g1-2', category: 'Caches', name: 'Temp', fullPath: 'C:\\Users\\u\\AppData\\Local\\Temp', sizeBytes: 1 * GB,
      lastUsedUtc: null, reason: 'TempOld', confidence: 'Certain', defaultSelected: true, isPersonal: false,
      tooLargeForRecycleBin: false, requiresAdmin: false, sizeUnknown: false },
  ],
}

async function startCleanThenLeave(user: ReturnType<typeof userEvent.setup>) {
  const fake = setup({ 'suggestions.get': () => SET, 'suggestions.clean': () => ({ started: true }) })
  await screen.findByText('C: 711,2 GB / 952,5 GB')
  act(() => {
    fake.emit('suggestions.ready', { generation: 1 })
    fake.emit('scan.done', DONE)
  })
  await user.click(await screen.findByRole('button', { name: tr.suggestions.cleanSelected }))
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: tr.clean.confirm }))
  await waitFor(() => expect(fake.callsTo('suggestions.clean')).toBe(1))
  await user.click(screen.getByRole('button', { name: tr.nav.diskMap }))
  return fake
}

test('navigating away during a clean and back shows the progress card, not the list', async () => {
  const user = userEvent.setup()
  const fake = await startCleanThenLeave(user)
  act(() => fake.emit('clean.progress', { done: 1, total: 2, name: 'Temp' }))
  await user.click(screen.getByRole('button', { name: tr.nav.suggestions }))

  const hero = screen.getByRole('region', { name: tr.suggestions.heroLabel })
  expect(within(hero).getByText('1/2 · Temp')).toBeInTheDocument()
  await act(async () => {})
  expect(screen.queryByRole('button', { name: tr.suggestions.cleanSelected })).not.toBeInTheDocument()
})

test('clean.done while on another screen, then back, shows the result card with the skipped list', async () => {
  const user = userEvent.setup()
  const fake = await startCleanThenLeave(user)
  act(() => fake.emit('clean.done', { freedBytes: 5 * GB, cleaned: 2, skipped: [{ name: 'Temp', reason: 'in_use' }] }))
  fake.responses['suggestions.get'] = () => new BridgeError('no_scan', 'gone')
  await user.click(screen.getByRole('button', { name: tr.nav.suggestions }))

  expect(screen.getByText(tr.clean.freedRecycled(5 * GB))).toBeInTheDocument()
  expect(screen.getByText('Temp — kullanımda')).toBeInTheDocument()
  await act(async () => {})
  expect(screen.getByRole('button', { name: tr.suggestions.rescan })).toBeInTheDocument()
})

test('startScreen gecmis opens history', async () => {
  setup({ 'app.info': () => ({ ...INFO, startScreen: 'gecmis', historyReset: false }), 'history.get': () => ({ points: [], growth: null }) })
  expect(await screen.findByRole('heading', { name: tr.history.heading })).toBeInTheDocument()
  expect(screen.getByRole('button', { name: tr.nav.history })).toHaveAttribute('aria-current', 'page')
})

test('app.navigate uygulamalar opens apps with unused filter', async () => {
  const fake = setup({
    'apps.list': () => ({ generation: 1, apps: [], elevated: true, pending: [] }),
    'settings.get': () => ({ staleThresholdMonths: 6 }),
  })
  await screen.findByText('C: 711,2 GB / 952,5 GB')
  act(() => fake.emit('app.navigate', { screen: 'uygulamalar' }))
  const chip = await screen.findByRole('button', { name: tr.apps.filter.unused(6) })
  expect(chip).toHaveAttribute('aria-pressed', 'true')
  expect(screen.getByRole('button', { name: tr.nav.apps })).toHaveAttribute('aria-current', 'page')
})

test('unknown screen ignored', async () => {
  const fake = setup()
  await screen.findByText('C: 711,2 GB / 952,5 GB')
  act(() => {
    fake.emit('app.navigate', { screen: 'nope' })
    fake.emit('app.navigate', { screen: null })
  })
  expect(screen.getByRole('button', { name: tr.nav.suggestions })).toHaveAttribute('aria-current', 'page')
})

test('historyReset shows notice once', async () => {
  const user = userEvent.setup()
  setup({ 'app.info': () => ({ ...INFO, startScreen: null, historyReset: true }) })
  expect(await screen.findByText(tr.history.resetNotice)).toBeInTheDocument()
  expect(screen.getAllByText(tr.history.resetNotice)).toHaveLength(1)
  await user.click(screen.getByRole('button', { name: tr.toast.dismiss }))
  expect(screen.queryByText(tr.history.resetNotice)).toBeNull()
})

function mockReducedMotion(matches: boolean) {
  const real = window.matchMedia
  window.matchMedia = ((q: string) => ({ matches, media: q, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia
  return () => {
    window.matchMedia = real
  }
}

test('screen transition class is absent when reduced motion', async () => {
  const restore = mockReducedMotion(true)
  try {
    setup()
    await screen.findByText('C: 711,2 GB / 952,5 GB')
    expect(document.querySelector('.screen-enter')).toBeNull()
  } finally {
    restore()
  }
})

test('screen transition class is present when motion is allowed', async () => {
  const restore = mockReducedMotion(false)
  try {
    setup()
    await screen.findByText('C: 711,2 GB / 952,5 GB')
    expect(document.querySelector('.screen-enter')).not.toBeNull()
  } finally {
    restore()
  }
})

const FREED = { ...INFO, freeBytes: 252.5 * GB }

test.each([
  ['scan.done', DONE],
  ['clean.done', { freedBytes: GB, cleaned: 1, skipped: [] }],
  ['clean.failed', { message: 'x' }],
  ['leftovers.done', { cleaned: 1, freedBytes: GB, backedUp: 0, skipped: [], kept: [] }],
])('disk usage in the sidebar is read again after %s', async (event, data) => {
  const fake = setup()
  await screen.findByText('C: 711,2 GB / 952,5 GB')
  fake.responses['app.info'] = () => ({ ...FREED, startScreen: 'gecmis' })
  act(() => fake.emit(event, data))
  expect(await screen.findByText('C: 700,0 GB / 952,5 GB')).toBeInTheDocument()
  // A refresh never moves the user to another screen.
  expect(screen.getByRole('button', { name: tr.nav.suggestions })).toHaveAttribute('aria-current', 'page')
})

test('disk usage in the sidebar is read again after the bin was emptied', async () => {
  const user = userEvent.setup()
  const fake = setup({
    'suggestions.get': () => ({ ...SET, recycleBin: { bytes: GB, count: 3 } }),
    'suggestions.emptyRecycleBin': () => ({ emptied: true }),
  })
  await screen.findByText('C: 711,2 GB / 952,5 GB')
  act(() => fake.emit('scan.done', DONE))
  await user.click(await screen.findByRole('button', { name: tr.recycleBin.action }))
  fake.responses['app.info'] = () => FREED
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: tr.recycleBin.action }))
  expect(await screen.findByText('C: 700,0 GB / 952,5 GB')).toBeInTheDocument()
})

test('stopping the first scan asks the host and then offers a new one', async () => {
  const user = userEvent.setup()
  const fake = setup({ 'scan.cancel': () => ({ cancelled: true }) })
  await user.click(await screen.findByRole('button', { name: 'Taramayı durdur' }))
  expect(fake.callsTo('scan.cancel')).toBe(1)
  act(() => fake.emit('scan.cancelled', {}))
  expect(await screen.findByText('Sonuçları görmek için diski yeniden tara.')).toBeInTheDocument()
})
