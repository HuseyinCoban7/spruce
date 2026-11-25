import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test } from 'vitest'
import { BridgeError } from '../../bridge'
import { formatBytes } from '../../format'
import type { ScanState } from '../../shell/useScan'
import { tr } from '../../strings/tr'
import { fakeBridge } from '../../testing/fakeBridge'
import DiskMap from './DiskMap'
import { EMPTY_LISTING, item, ROOT_LISTING, USERS_LISTING } from './fixtures'
import type { Listing } from './types'

const SCANNING: ScanState = { phase: 'scanning', filesSeen: 12345, bytesSeen: 2048, currentPath: 'C:\\Windows\\System32' }
const DONE: ScanState = {
  phase: 'done',
  filesSeen: 0,
  bytesSeen: 0,
  done: { rootPath: 'C:\\', totalBytes: 1600, elapsedMs: 1234, scannerName: 'MFT', skippedCount: 0 },
}

const LISTINGS: Record<string, Listing> = {
  'C:\\': ROOT_LISTING,
  'C:\\Users': USERS_LISTING,
  'C:\\Empty': EMPTY_LISTING,
}

function setup(scan: ScanState = DONE, listings: Record<string, Listing> = LISTINGS) {
  const fake = fakeBridge({
    'disk.children': (p: { path: string }) => listings[p.path] ?? new BridgeError('not_found', p.path),
    'disk.openInExplorer': () => ({ opened: true }),
    'protection.add': () => ({}),
  })
  const view = render(<DiskMap bridge={fake.bridge} scan={scan} />)
  return { fake, ...view }
}

const bars = () => screen.getByRole('list', { name: tr.diskMap.barsHeading })
const crumbs = () => screen.getByRole('navigation', { name: tr.breadcrumb.label })

async function loaded(scan: ScanState = DONE, listings?: Record<string, Listing>) {
  const s = setup(scan, listings)
  await screen.findByRole('list', { name: tr.diskMap.barsHeading })
  return s
}

test('while the scan runs the map shows the scanning state and loads nothing', async () => {
  const { fake } = setup(SCANNING)
  expect(screen.getByRole('heading', { name: tr.diskMap.heading })).toBeInTheDocument()
  expect(screen.getByText(tr.diskMap.scanning)).toBeInTheDocument()
  expect(screen.getByText(tr.scan.progress(12345, 2048))).toBeInTheDocument()
  expect(screen.getByText('C:\\Windows\\System32')).toBeInTheDocument()
  await act(async () => {})
  expect(fake.callsTo('disk.children')).toBe(0)
})

test('when the scan finishes the map loads C:\\ by itself, without starting a scan or reading app.info', async () => {
  const fake = fakeBridge({ 'disk.children': () => ROOT_LISTING })
  const { rerender } = render(<DiskMap bridge={fake.bridge} scan={SCANNING} />)
  rerender(<DiskMap bridge={fake.bridge} scan={DONE} />)

  expect(await screen.findByRole('button', { name: 'Users' })).toBeInTheDocument()
  expect(fake.calls).toEqual([['disk.children', { path: 'C:\\' }]])
  expect(within(crumbs()).getByText('C:\\')).toHaveAttribute('aria-current', 'page')
  expect(screen.getByText(formatBytes(1600), { selector: '.location-size' })).toBeInTheDocument()
  expect(screen.getByRole('list', { name: tr.diskMap.typesHeading })).toBeInTheDocument()
  expect(screen.getByRole('list', { name: tr.diskMap.agesHeading })).toBeInTheDocument()
})

test('no_scan from the host shows the gentle waiting state, not an error', async () => {
  const fake = fakeBridge({ 'disk.children': () => new BridgeError('no_scan', 'no scan') })
  render(<DiskMap bridge={fake.bridge} scan={DONE} />)
  expect(await screen.findByText(tr.diskMap.waiting)).toBeInTheDocument()
  expect(screen.queryByRole('alert')).toBeNull()
  expect(screen.queryByText(tr.error.no_scan)).toBeNull()
})

test('clicking a folder bar drills into it and updates breadcrumb and charts', async () => {
  const user = userEvent.setup()
  const { fake } = await loaded()

  await user.click(screen.getByRole('button', { name: 'Users' }))
  expect(await screen.findByRole('button', { name: 'docs' })).toBeInTheDocument()
  expect(fake.calls).toContainEqual(['disk.children', { path: 'C:\\Users' }])
  expect(within(crumbs()).getByText('Users')).toHaveAttribute('aria-current', 'page')
  const legend = screen.getByRole('list', { name: tr.diskMap.typesHeading })
  expect(within(legend).getAllByRole('listitem')).toHaveLength(1)
  expect(within(legend).getByText(tr.diskMap.categories[3])).toBeInTheDocument()
})

test('breadcrumb navigates up and charts reload', async () => {
  const user = userEvent.setup()
  const { fake } = await loaded()
  await user.click(screen.getByRole('button', { name: 'Users' }))
  await screen.findByRole('button', { name: 'docs' })

  await user.click(within(crumbs()).getByRole('button', { name: 'C:\\' }))
  expect(await screen.findByRole('button', { name: 'Windows' })).toBeInTheDocument()
  expect(fake.calls.filter(([m]) => m === 'disk.children').map(([, p]) => p)).toEqual([
    { path: 'C:\\' },
    { path: 'C:\\Users' },
    { path: 'C:\\' },
  ])
  expect(within(crumbs()).queryByText('Users')).toBeNull()
  const legend = screen.getByRole('list', { name: tr.diskMap.typesHeading })
  expect(within(legend).getAllByRole('listitem')).toHaveLength(5)
})

test('disk map has no recycle/delete control anywhere', async () => {
  const user = userEvent.setup()
  const { fake, container } = await loaded()
  const check = () => {
    for (const b of screen.queryAllByRole('button')) expect(b).not.toHaveAccessibleName(/Geri Dönüşüm|Sil|Gönder/)
    expect(container).not.toHaveTextContent(/Geri Dönüşüm|Çöp|Kalıcı/)
  }
  check()
  await user.click(screen.getByRole('button', { name: 'Users' }))
  await screen.findByRole('button', { name: 'docs' })
  check()
  expect(fake.calls.some(([m]) => /recycle|delete/i.test(m))).toBe(false)
})

test('empty folder shows Bu klasör boş', async () => {
  const user = userEvent.setup()
  const emptyDir = item('Empty', 'C:\\', 0, { fileCount: 0, lastUsedUtc: null })
  const listings = { ...LISTINGS, 'C:\\': { ...ROOT_LISTING, items: [...ROOT_LISTING.items, emptyDir] } }
  const { container } = await loaded(DONE, listings)

  await user.click(screen.getByRole('button', { name: 'Empty' }))
  expect(await screen.findByText(tr.diskMap.emptyFolder)).toBeInTheDocument()
  expect(within(crumbs()).getByText('Empty')).toHaveAttribute('aria-current', 'page')
  expect(screen.queryByRole('list', { name: tr.diskMap.barsHeading })).toBeNull()
  expect(screen.queryByRole('list', { name: tr.diskMap.typesHeading })).toBeNull()
  expect(screen.queryByRole('list', { name: tr.diskMap.agesHeading })).toBeNull()
  expect(container.innerHTML).not.toMatch(/NaN/)
})

test('explorer returning opened=false shows an error', async () => {
  const user = userEvent.setup()
  const { fake } = await loaded()
  fake.responses['disk.openInExplorer'] = () => ({ opened: false })
  await user.click(screen.getByRole('button', { name: tr.actions.forItem(tr.actions.explorer, 'big.iso') }))
  expect(await screen.findByRole('alert')).toHaveTextContent(tr.toast.explorerFailed)
  expect(fake.calls).toContainEqual(['disk.openInExplorer', { path: 'C:\\big.iso' }])
})

test('add to protection list calls protection.add, confirms and reloads the current folder', async () => {
  const user = userEvent.setup()
  const { fake } = await loaded()
  await user.click(within(bars()).getByRole('button', { name: tr.actions.forItem(tr.actions.protect, 'Users') }))
  await waitFor(() => expect(fake.calls).toContainEqual(['protection.add', { path: 'C:\\Users' }]))
  expect(await screen.findByRole('status')).toHaveTextContent(tr.toast.protectAdded('Users'))
  await waitFor(() => expect(fake.callsTo('disk.children')).toBe(2))
})

test('failed disk.children on drill-down leaves crumbs and charts on the previous folder', async () => {
  const user = userEvent.setup()
  const { fake } = await loaded()
  fake.responses['disk.children'] = () => new BridgeError('not_found', 'gone')
  await user.click(screen.getByRole('button', { name: 'Users' }))
  expect(await screen.findByRole('alert')).toHaveTextContent(tr.error.not_found)
  expect(within(crumbs()).queryByText('Users')).toBeNull()
  expect(screen.getByRole('button', { name: 'Windows' })).toBeInTheDocument()
})

test('a slow earlier load cannot overwrite the folder the user moved to', async () => {
  const user = userEvent.setup()
  const { fake } = await loaded()
  let finishUsers!: (l: Listing) => void
  const windows: Listing = { ...USERS_LISTING, path: 'C:\\Windows', items: [item('System32', 'C:\\Windows', 300)] }
  fake.responses['disk.children'] = (p: { path: string }) =>
    p.path === 'C:\\Users' ?new Promise<Listing>((res) => (finishUsers = res)) : windows

  await user.click(screen.getByRole('button', { name: 'Users' }))
  await user.click(screen.getByRole('button', { name: 'Windows' }))
  expect(await screen.findByRole('button', { name: 'System32' })).toBeInTheDocument()

  await act(async () => finishUsers(USERS_LISTING))
  expect(screen.queryByRole('button', { name: 'docs' })).toBeNull()
  expect(screen.getByRole('button', { name: 'System32' })).toBeInTheDocument()
  expect(within(crumbs()).getByText('Windows')).toHaveAttribute('aria-current', 'page')
  expect(within(crumbs()).queryByText('Users')).toBeNull()
})
