import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, expect, test, vi } from 'vitest'
import { BridgeError, type Bridge } from '../../bridge'
import { tr } from '../../strings/tr'
import DiskMap from './DiskMap'
import { ROOT_LISTING } from './fixtures'
import type { Listing } from './types'

const INFO = { isElevated: true, volume: 'C:\\', freeBytes: 1024 ** 3, totalBytes: 5 * 1024 ** 3 }
const SUB: Listing = {
  path: 'C:\\Users', sizeBytes: 300, smallFilesBytes: 0, smallFilesCount: 0,
  items: [{ name: 'docs', fullPath: 'C:\\Users\\docs', sizeBytes: 300, isDirectory: true, fileCount: 1, protection: null, isPersonal: false }],
}
const PERSONAL: Listing = {
  ...ROOT_LISTING,
  items: [
    { name: 'Belgelerim', fullPath: 'C:\\Belgelerim', sizeBytes: 900, isDirectory: true, fileCount: 3, protection: null, isPersonal: true },
    ROOT_LISTING.items[0],
  ],
}

let handlers: Record<string, (d: unknown) => void>
let calls: Array<[string, unknown]>
let responses: Record<string, (p: any) => unknown>

function makeBridge(): Bridge {
  return {
    call: vi.fn(async (method: string, params?: object) => {
      calls.push([method, params])
      const r = responses[method]
      if (!r) throw new Error('unexpected ' + method)
      const v = r(params)
      if (v instanceof Error) throw v
      return v
    }) as Bridge['call'],
    onEvent: (name, h) => {
      handlers[name] = h
      return () => {}
    },
  }
}

const emit = (name: string, data: unknown) => act(() => handlers[name](data))
const DONE = { rootPath: 'C:\\', totalBytes: 1600, elapsedMs: 1234, scannerName: 'fake', skippedCount: 0 }

beforeEach(() => {
  handlers = {}
  calls = []
  responses = {
    'app.info': () => INFO,
    'scan.start': () => ({ started: true }),
    'disk.children': (p) => (p.path === 'C:\\Users' ? SUB : ROOT_LISTING),
    'disk.recycle': () => ({ outcome: 'Recycled', detail: null }),
    'disk.openInExplorer': () => ({ opened: true }),
    'protection.add': () => ({}),
    'app.restartElevated': () => ({}),
  }
})

async function renderLoaded(listing: Listing = ROOT_LISTING) {
  responses['disk.children'] = (p) => (p.path === 'C:\\Users' ? SUB : listing)
  render(<DiskMap bridge={makeBridge()} />)
  await screen.findByText(tr.diskMap.usage('C:\\', 4 * 1024 ** 3, 5 * 1024 ** 3))
  await emit('scan.done', DONE)
  await screen.findByRole('list', { name: tr.diskMap.listHeading })
}

test('shows disk usage on open and an elevation banner only when not elevated', async () => {
  responses['app.info'] = () => ({ ...INFO, isElevated: false })
  const user = userEvent.setup()
  render(<DiskMap bridge={makeBridge()} />)
  expect(await screen.findByText('C: 4,0 GB / 5,0 GB')).toBeInTheDocument()
  await user.click(screen.getByRole('button', { name: tr.elevation.button }))
  expect(calls).toContainEqual(['app.restartElevated', undefined])
})

test('no elevation banner when already elevated', async () => {
  render(<DiskMap bridge={makeBridge()} />)
  await screen.findByText(/C: 4,0 GB/)
  expect(screen.queryByText(tr.elevation.banner)).toBeNull()
})

test('scan shows progress, then loads root children on scan.done', async () => {
  const user = userEvent.setup()
  render(<DiskMap bridge={makeBridge()} />)
  await user.click(await screen.findByRole('button', { name: tr.scan.start }))
  expect(calls).toContainEqual(['scan.start', undefined])
  await emit('scan.progress', { filesSeen: 10, bytesSeen: 2048, currentPath: 'C:\\x' })
  expect(screen.getByText(tr.scan.progress(10, 2048))).toBeInTheDocument()
  expect(screen.getByText('C:\\x')).toBeInTheDocument()
  await emit('scan.done', DONE)
  expect(await screen.findByRole('button', { name: 'Windows' })).toBeInTheDocument()
  expect(calls).toContainEqual(['disk.children', { path: 'C:\\' }])
})

test('clicking a directory loads its children and updates breadcrumb', async () => {
  const user = userEvent.setup()
  await renderLoaded()
  await user.click(screen.getByRole('button', { name: 'Users' }))
  expect(await screen.findByRole('button', { name: 'docs' })).toBeInTheDocument()
  expect(calls).toContainEqual(['disk.children', { path: 'C:\\Users' }])
  const nav = screen.getByRole('navigation', { name: tr.breadcrumb.label })
  expect(within(nav).getByText('Users')).toHaveAttribute('aria-current', 'page')
  await user.click(within(nav).getByRole('button', { name: 'C:\\' }))
  expect(await screen.findByRole('button', { name: 'Windows' })).toBeInTheDocument()
  expect(within(nav).queryByText('Users')).toBeNull()
})

test('non-personal item recycle sends personalConfirmed=false after confirm', async () => {
  const user = userEvent.setup()
  await renderLoaded()
  await user.click(screen.getByRole('button', { name: new RegExp(tr.actions.recycle + ': big.iso') }))
  const dialog = screen.getByRole('dialog')
  expect(dialog).toHaveAttribute('aria-modal', 'true')
  expect(within(dialog).queryByText(tr.confirm.personal)).toBeNull()
  expect(within(dialog).getByText(tr.confirm.body('big.iso', 800))).toBeInTheDocument()
  expect(within(dialog).getByRole('button', { name: tr.confirm.cancel })).toHaveFocus()
  await user.click(within(dialog).getByRole('button', { name: tr.confirm.ok }))
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
  expect(calls).toContainEqual(['disk.recycle', { path: 'C:\\big.iso', sizeBytes: 800, personalConfirmed: false }])
  expect(await screen.findByText(tr.outcome.Recycled)).toBeInTheDocument()
  // Recycled -> current folder reloaded
  expect(calls.filter(([m]) => m === 'disk.children').length).toBe(2)
})

test('personal item recycle shows personal warning and sends personalConfirmed=true', async () => {
  const user = userEvent.setup()
  await renderLoaded(PERSONAL)
  await user.click(screen.getByRole('button', { name: new RegExp(tr.actions.recycle + ': Belgelerim') }))
  const dialog = screen.getByRole('dialog')
  expect(within(dialog).getByText(tr.confirm.personal)).toBeInTheDocument()
  await user.click(within(dialog).getByRole('button', { name: tr.confirm.ok }))
  await waitFor(() =>
    expect(calls).toContainEqual(['disk.recycle', { path: 'C:\\Belgelerim', sizeBytes: 900, personalConfirmed: true }]),
  )
})

test('Esc and cancel close the dialog without calling disk.recycle', async () => {
  const user = userEvent.setup()
  await renderLoaded()
  await user.click(screen.getByRole('button', { name: new RegExp(tr.actions.recycle + ': big.iso') }))
  await user.keyboard('{Escape}')
  expect(screen.queryByRole('dialog')).toBeNull()
  expect(calls.find(([m]) => m === 'disk.recycle')).toBeUndefined()
})

test('failed outcome shows its Turkish message and does not reload', async () => {
  responses['disk.recycle'] = () => ({ outcome: 'Failed', detail: 'x' })
  const user = userEvent.setup()
  await renderLoaded()
  await user.click(screen.getByRole('button', { name: new RegExp(tr.actions.recycle + ': big.iso') }))
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: tr.confirm.ok }))
  expect(await screen.findByText(tr.outcome.Failed)).toBeInTheDocument()
  expect(calls.filter(([m]) => m === 'disk.children').length).toBe(1)
})

test('bridge error is mapped to Turkish text', async () => {
  responses['scan.start'] = () => new BridgeError('scan_busy', 'busy')
  const user = userEvent.setup()
  render(<DiskMap bridge={makeBridge()} />)
  await user.click(await screen.findByRole('button', { name: tr.scan.start }))
  expect(await screen.findByText(tr.error.scan_busy)).toBeInTheDocument()
})

test('explorer returning opened=false shows an error', async () => {
  responses['disk.openInExplorer'] = () => ({ opened: false })
  const user = userEvent.setup()
  await renderLoaded()
  await user.click(screen.getByRole('button', { name: new RegExp(tr.actions.explorer + ': big.iso') }))
  expect(await screen.findByText(tr.toast.explorerFailed)).toBeInTheDocument()
})

test('add to protection list calls protection.add and reloads', async () => {
  const user = userEvent.setup()
  await renderLoaded()
  await user.click(screen.getByRole('button', { name: new RegExp(tr.actions.protect + ': big.iso') }))
  await waitFor(() => expect(calls).toContainEqual(['protection.add', { path: 'C:\\big.iso' }]))
  await waitFor(() => expect(calls.filter(([m]) => m === 'disk.children').length).toBe(2))
})

test('failed disk.children on openDir leaves crumbs and list on the previous folder', async () => {
  const user = userEvent.setup()
  await renderLoaded()
  responses['disk.children'] = () => new BridgeError('not_found', 'gone')
  await user.click(screen.getByRole('button', { name: 'Users' }))
  expect(await screen.findByText(tr.error.not_found)).toBeInTheDocument()
  const nav = screen.getByRole('navigation', { name: tr.breadcrumb.label })
  expect(within(nav).queryByText('Users')).toBeNull()
  expect(screen.getByRole('button', { name: 'Windows' })).toBeInTheDocument()
})

test('navigating while a recycle is pending: the late reload shows the folder the user is in', async () => {
  const user = userEvent.setup()
  await renderLoaded()
  let finish!: (v: unknown) => void
  const gate = new Promise((res) => (finish = res))
  responses['disk.recycle'] = () => gate
  await user.click(screen.getByRole('button', { name: new RegExp(tr.actions.recycle + ': big.iso') }))
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: tr.confirm.ok }))
  await user.click(screen.getByRole('button', { name: 'Users' }))
  expect(await screen.findByRole('button', { name: 'docs' })).toBeInTheDocument()
  await act(async () => finish({ outcome: 'Recycled', detail: null }))
  await screen.findByText(tr.outcome.Recycled)
  expect(screen.getByRole('button', { name: 'docs' })).toBeInTheDocument()
  expect(screen.queryByRole('button', { name: 'Windows' })).toBeNull()
  const nav = screen.getByRole('navigation', { name: tr.breadcrumb.label })
  expect(within(nav).getByText('Users')).toHaveAttribute('aria-current', 'page')
})

test.each([
  ['MFT', 'Hızlı tarama (MFT)'],
  ['FolderWalk', 'Klasör taraması'],
  ['FolderWalk (MFT unavailable)', 'Klasör taraması (hızlı tarama kullanılamadı)'],
])('scan summary names the scanner %s in Turkish', async (scannerName, label) => {
  render(<DiskMap bridge={makeBridge()} />)
  await screen.findByText(/C: 4,0 GB/)
  await emit('scan.done', { ...DONE, scannerName })
  expect(await screen.findByText((text) => text.includes(label))).toBeInTheDocument()
  expect(tr.scan.scanner(scannerName)).toBe(label)
})

test('scan summary shows skipped folder count only when > 0', async () => {
  render(<DiskMap bridge={makeBridge()} />)
  await screen.findByText(/C: 4,0 GB/)
  await emit('scan.done', { ...DONE, scannerName: 'MFT', skippedCount: 0 })
  await screen.findByText(/Hızlı tarama \(MFT\)/)
  expect(screen.queryByText(/klasöre erişilemedi/)).toBeNull()
  await emit('scan.done', { ...DONE, scannerName: 'FolderWalk', skippedCount: 3 })
  expect(await screen.findByText(new RegExp(tr.scan.skipped(3)))).toBeInTheDocument()
  expect(tr.scan.skipped(3)).toBe('3 klasöre erişilemedi')
})

test('scan.fallback shows the switching notice; fallbackReason is shown under the summary', async () => {
  const user = userEvent.setup()
  render(<DiskMap bridge={makeBridge()} />)
  await user.click(await screen.findByRole('button', { name: tr.scan.start }))
  await emit('scan.progress', { filesSeen: 10, bytesSeen: 2048, currentPath: 'C:\\x' })
  await emit('scan.fallback', { reason: 'volume busy' })
  expect(screen.getByText('Hızlı tarama başarısız oldu, klasör taramasına geçiliyor…')).toBeInTheDocument()
  expect(screen.queryByText(tr.scan.progress(10, 2048))).toBeNull()
  await emit('scan.done', { ...DONE, scannerName: 'FolderWalk (MFT unavailable)', fallbackReason: 'volume busy' })
  const reason = await screen.findByText(tr.scan.fallbackReason('volume busy'))
  expect(reason).toHaveClass('muted')
  expect(screen.queryByText(tr.scan.fallbackStarted)).toBeNull()
})

test('while a recycle is pending the row shows Gönderiliyor…, its actions are disabled and a second recycle is not sent', async () => {
  const user = userEvent.setup()
  await renderLoaded(PERSONAL)
  let finish!: (v: unknown) => void
  responses['disk.recycle'] = () => new Promise((res) => (finish = res))
  await user.click(screen.getByRole('button', { name: new RegExp(tr.actions.recycle + ': big.iso') }))
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: tr.confirm.ok }))
  const row = screen.getByRole('listitem', { name: 'big.iso' })
  expect(within(row).getByText('Gönderiliyor…')).toBeInTheDocument()
  expect(tr.actions.sending).toBe('Gönderiliyor…')
  for (const b of within(row).getAllByRole('button')) expect(b).toBeDisabled()
  // second recycle attempts: same item and another item
  await user.click(within(row).getByRole('button', { name: new RegExp(tr.actions.recycle) }))
  await user.click(screen.getByRole('button', { name: new RegExp(tr.actions.recycle + ': Belgelerim') }))
  const dialog = screen.queryByRole('dialog')
  if (dialog) await user.click(within(dialog).getByRole('button', { name: tr.confirm.ok }))
  expect(calls.filter(([m]) => m === 'disk.recycle').length).toBe(1)
  await act(async () => finish({ outcome: 'Recycled', detail: null }))
  await screen.findByText(tr.outcome.Recycled)
  expect(screen.queryByText('Gönderiliyor…')).toBeNull()
})

test('treemap tile of the item being recycled is not clickable while pending', async () => {
  const user = userEvent.setup()
  await renderLoaded(PERSONAL)
  let finish!: (v: unknown) => void
  responses['disk.recycle'] = () => new Promise((res) => (finish = res))
  await user.click(screen.getByRole('button', { name: new RegExp(tr.actions.recycle + ': Belgelerim') }))
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: tr.confirm.ok }))
  const before = calls.filter(([m]) => m === 'disk.children').length
  const tile = screen.getByRole('img', { name: /^Belgelerim – / })
  await user.click(tile)
  expect(calls.filter(([m]) => m === 'disk.children').length).toBe(before)
  await act(async () => finish({ outcome: 'Failed', detail: null }))
  await screen.findByText(tr.outcome.Failed)
})

test.each([
  ['TooLargeForRecycleBin', 'capacity unknown', 'Geri Dönüşüm Kutusu kapasitesi okunamadı; güvenlik için silme yapılmadı.'],
  ['Failed', 'access denied', 'Erişim reddedildi. Yönetici olarak yeniden başlatmayı deneyin.'],
  ['TooLargeForRecycleBin', null, tr.outcome.TooLargeForRecycleBin],
  ['Failed', 'SHFileOperation 0x20', tr.outcome.Failed],
])('outcome %s with detail %s shows the matching Turkish message', async (outcome, detail, text) => {
  responses['disk.recycle'] = () => ({ outcome, detail })
  const user = userEvent.setup()
  await renderLoaded()
  await user.click(screen.getByRole('button', { name: new RegExp(tr.actions.recycle + ': big.iso') }))
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: tr.confirm.ok }))
  expect(await screen.findByText(text)).toBeInTheDocument()
})

test('confirm dialog focuses Vazgeç first and Enter cancels instead of confirming', async () => {
  const user = userEvent.setup()
  await renderLoaded()
  await user.click(screen.getByRole('button', { name: new RegExp(tr.actions.recycle + ': big.iso') }))
  const dialog = screen.getByRole('dialog')
  expect(within(dialog).getByRole('button', { name: tr.confirm.cancel })).toHaveFocus()
  await user.keyboard('{Enter}')
  expect(screen.queryByRole('dialog')).toBeNull()
  expect(calls.find(([m]) => m === 'disk.recycle')).toBeUndefined()
})
