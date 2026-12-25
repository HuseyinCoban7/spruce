import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test, vi } from 'vitest'
import { BridgeError } from '../../bridge'
import { useClean } from '../../shell/useClean'
import type { ScanState } from '../../shell/useScan'
import { tr } from '../../strings/tr'
import { fakeBridge } from '../../testing/fakeBridge'
import { HUGE, item, MB, POSTMAN, SET, WINTEMP } from './fixtures'
import { Suggestions } from './Suggestions'

// The clean state lives in the shell (useClean), as in App.
function Harness(props: { bridge: ReturnType<typeof fakeBridge>['bridge']; scan: ScanState; onRescan(): void; onCancelScan(): void; onElevate(): void }) {
  const { bridge, scan, onRescan, onCancelScan, onElevate } = props
  const clean = useClean(bridge)
  return <Suggestions bridge={bridge} scan={scan} clean={clean} elevateBlocked={null} onElevate={onElevate} onRescan={onRescan} onCancelScan={onCancelScan} />
}

const DONE: ScanState = {
  phase: 'done',
  filesSeen: 0,
  bytesSeen: 0,
  done: { rootPath: 'C:\\', totalBytes: 1600, elapsedMs: 1234, scannerName: 'MFT', skippedCount: 0 },
}
const LEFT = tr.suggestions.categories.Leftovers.title
const CACHE = tr.suggestions.categories.Caches.title
const STALE = tr.suggestions.categories.StaleFiles.title

function setup(responses: Record<string, (p: any) => unknown> = {}, scan: ScanState = DONE) { // eslint-disable-line @typescript-eslint/no-explicit-any
  const onRescan = vi.fn()
  const onElevate = vi.fn()
  const onCancelScan = vi.fn()
  const fake = fakeBridge({
    'suggestions.get': () => SET,
    'suggestions.clean': () => ({ started: true }),
    'suggestions.emptyRecycleBin': () => ({ emptied: true }),
    'disk.openInExplorer': () => ({ opened: true }),
    ...responses,
  })
  const view = render(<Harness bridge={fake.bridge} scan={scan} onRescan={onRescan} onCancelScan={onCancelScan} onElevate={onElevate} />)
  const setScan = (next: ScanState) => view.rerender(<Harness bridge={fake.bridge} scan={next} onRescan={onRescan} onCancelScan={onCancelScan} onElevate={onElevate} />)
  return { fake, onRescan, onCancelScan, onElevate, setScan, user: userEvent.setup(), ...view }
}

const hero = () => screen.getByRole('region', { name: tr.suggestions.heroLabel })
const heroTotal = (text: string) => expect(within(hero()).getByText(text)).toBeInTheDocument()
const categoryBox = (title: string) => screen.getByRole('checkbox', { name: tr.suggestions.selectAll(title) })
const cleanButton = () => within(hero()).getByRole('button', { name: tr.suggestions.cleanSelected })

async function ready(responses?: Record<string, (p: any) => unknown>) { // eslint-disable-line @typescript-eslint/no-explicit-any
  const s = setup(responses)
  await screen.findByText(tr.suggestions.safeLabel)
  return s
}

async function review(user: ReturnType<typeof userEvent.setup>, title: string) {
  await user.click(screen.getByRole('button', { name: tr.suggestions.reviewFor(title) }))
  return screen.getByRole('dialog', { name: title })
}

test('hero total sums only selected and selectable items', async () => {
  const { user } = await ready()
  // Postman 50 + Temp 200 + npm 100; the too-large and admin items are excluded although the host preselects them.
  heroTotal('350,0 MB')
  expect(within(hero()).getByText(tr.suggestions.selectedCount(3), { exact: false })).toBeInTheDocument()

  const panel = await review(user, LEFT)
  await user.click(within(panel).getByRole('checkbox', { name: 'Zoom' }))
  await user.keyboard('{Escape}')
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  heroTotal('380,0 MB')

  const caches = await review(user, CACHE)
  await user.click(within(caches).getByRole('checkbox', { name: 'npm' }))
  await user.click(within(caches).getByRole('button', { name: tr.review.done }))
  heroTotal('280,0 MB')
})

test('category checkbox toggles all selectable items in that category', async () => {
  const { user } = await ready()
  const box = categoryBox(LEFT)
  expect(box).not.toBeChecked()
  expect(box).toHaveProperty('indeterminate', true)
  expect(categoryBox(CACHE)).toBeChecked()

  await user.click(box)
  expect(box).toBeChecked()
  expect(box).toHaveProperty('indeterminate', false)
  heroTotal('380,0 MB')

  await user.click(box)
  expect(box).not.toBeChecked()
  heroTotal('300,0 MB')

  await user.click(categoryBox(CACHE))
  heroTotal('0 B')
  expect(cleanButton()).toBeDisabled()
})

test('too-large and admin-required items are not selectable and not counted', async () => {
  const { user, fake } = await ready()
  await user.click(categoryBox(LEFT))
  heroTotal('380,0 MB')

  const panel = await review(user, LEFT)
  const huge = within(panel).getByRole('listitem', { name: 'HugeTool' })
  const admin = within(panel).getByRole('listitem', { name: 'OldVendor' })
  expect(within(huge).getByRole('checkbox', { name: 'HugeTool' })).toBeDisabled()
  expect(within(huge).getByRole('checkbox', { name: 'HugeTool' })).not.toBeChecked()
  expect(within(huge).getByText(tr.review.tooLarge)).toBeInTheDocument()
  expect(within(admin).getByRole('checkbox', { name: 'OldVendor' })).toBeDisabled()
  expect(within(admin).getByText(tr.review.admin)).toBeInTheDocument()

  await user.click(within(huge).getByRole('button', { name: tr.actions.forItem(tr.actions.explorer, 'HugeTool') }))
  await waitFor(() => expect(fake.calls).toContainEqual(['disk.openInExplorer', { path: HUGE.fullPath }]))
  await user.keyboard('{Escape}')
  heroTotal('380,0 MB')
})

test('Windows Temp with unknown size is never selected or counted; its hint restarts elevated', async () => {
  const { user, fake, onElevate } = await ready({
    'suggestions.get': () => ({ ...SET, items: [...SET.items, WINTEMP] }),
  })
  // Same totals as without it: Postman 50 + Temp 200 + npm 100.
  heroTotal('350,0 MB')
  expect(within(hero()).getByText(tr.suggestions.selectedCount(3), { exact: false })).toBeInTheDocument()
  const cacheRow = screen.getByRole('listitem', { name: CACHE })
  expect(within(cacheRow).getByText('300,0 MB')).toBeInTheDocument()

  await user.click(categoryBox(CACHE)) // all → none
  await user.click(categoryBox(CACHE)) // none → all selectable
  heroTotal('350,0 MB')

  const panel = await review(user, CACHE)
  const win = within(panel).getByRole('listitem', { name: 'Windows Temp' })
  expect(within(win).getByText(tr.review.sizeUnknown)).toBeInTheDocument()
  expect(within(panel).queryByText('999,0 MB')).not.toBeInTheDocument()
  expect(within(panel).getByText(tr.review.selected(2, 300 * MB))).toBeInTheDocument()
  expect(within(win).getByRole('checkbox', { name: 'Windows Temp' })).not.toBeChecked()
  await user.click(within(win).getByRole('button', { name: tr.review.restartElevated }))
  expect(onElevate).toHaveBeenCalledOnce()

  await user.keyboard('{Escape}')
  await user.click(cleanButton())
  const dialog = screen.getByRole('dialog', { name: tr.clean.confirmTitle })
  expect(within(dialog).getByText(/geçici dosyalar ve önbellekler kalıcı silinir/)).toBeInTheDocument()
  expect(within(dialog).getByText(tr.clean.summary(3, 350 * MB, true, true))).toBeInTheDocument()
  await user.click(within(dialog).getByRole('button', { name: tr.clean.confirm }))
  await waitFor(() => expect(fake.callsTo('suggestions.clean')).toBe(1))
  const sent = fake.calls.find(([m]) => m === 'suggestions.clean')![1] as { ids: string[] }
  expect(sent.ids).not.toContain('w')
})

test('clean confirm with a personal item requires the extra checkbox and sends personalConfirmed true', async () => {
  const { user, fake } = await ready()
  const stale = await review(user, STALE)
  await user.click(within(stale).getByRole('checkbox', { name: 'old.iso' }))
  await user.keyboard('{Escape}')

  await user.click(cleanButton())
  const dialog = screen.getByRole('dialog', { name: tr.clean.confirmTitle })
  expect(within(dialog).getByText(tr.clean.summary(4, 350 * MB + 4096 * MB, true, true))).toBeInTheDocument()
  const ok = within(dialog).getByRole('button', { name: tr.clean.confirm })
  expect(ok).toBeDisabled()

  await user.click(within(dialog).getByRole('checkbox', { name: tr.clean.personalConfirm }))
  expect(ok).toBeEnabled()
  await user.click(ok)
  await waitFor(() =>
    expect(fake.calls).toContainEqual(['suggestions.clean', { ids: ['p', 't', 'n', 'i'], personalConfirmed: true }]),
  )
})

test('clean flow shows progress then result with mapped skip reasons', async () => {
  const { user, fake, onRescan } = await ready()
  await user.click(cleanButton())
  const dialog = screen.getByRole('dialog', { name: tr.clean.confirmTitle })
  expect(within(dialog).queryByRole('checkbox')).not.toBeInTheDocument()
  await user.click(within(dialog).getByRole('button', { name: tr.clean.confirm }))
  await waitFor(() =>
    expect(fake.calls).toContainEqual(['suggestions.clean', { ids: ['p', 't', 'n'], personalConfirmed: false }]),
  )
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  expect(within(hero()).getByText(tr.clean.running)).toBeInTheDocument()
  expect(screen.getByRole('heading', { name: tr.clean.running })).toHaveFocus()

  act(() => fake.emit('clean.progress', { done: 1, total: 3, name: 'Temp' }))
  expect(within(hero()).getByText('1/3 · Temp')).toBeInTheDocument()
  expect(within(hero()).getByRole('progressbar')).toHaveAttribute('aria-valuenow', '1')

  act(() =>
    fake.emit('clean.done', {
      freedBytes: 250 * MB,
      cleaned: 2,
      skipped: [
        { name: 'Postman', reason: 'changed' },
        { name: 'Temp', reason: 'in_use' },
      ],
    }),
  )
  expect(within(hero()).getByText(tr.clean.doneLabel)).toBeInTheDocument()
  expect(screen.getByText(tr.clean.freedRecycled(250 * MB))).toBeInTheDocument()
  expect(screen.getByText(tr.clean.cleaned(2))).toBeInTheDocument()
  expect(screen.getByText(tr.clean.skippedTitle(2))).toBeInTheDocument()
  expect(screen.getByText('Postman — kullanıldı ya da değişti')).toBeInTheDocument()
  expect(screen.getByText('Temp — kullanımda')).toBeInTheDocument()
  // The suggestions are gone on the host: no stale list under the result.
  expect(screen.queryByRole('checkbox')).not.toBeInTheDocument()

  await user.click(screen.getByRole('button', { name: tr.suggestions.rescan }))
  expect(onRescan).toHaveBeenCalledTimes(1)
})

test('confirm warns when the selected recycle total exceeds the room left in the bin', async () => {
  // Preselected: Postman 50 MB (recycled) + Temp and npm (caches, deleted: they do not count against the bin).
  const { user } = await ready({ 'suggestions.get': () => ({ ...SET, recycleBudgetBytes: 30 * MB }) })
  await user.click(cleanButton())
  const dialog = screen.getByRole('dialog', { name: tr.clean.confirmTitle })

  expect(within(dialog).getByText(tr.clean.binFullWarning(50 * MB, 30 * MB))).toBeInTheDocument()
  // A warning, not a block: the host skips what does not fit as bin_full.
  expect(within(dialog).getByRole('button', { name: tr.clean.confirm })).toBeEnabled()
})

test('confirm shows no bin warning when the selection fits or the room is unknown', async () => {
  const fits = await ready({ 'suggestions.get': () => ({ ...SET, recycleBudgetBytes: 50 * MB }) })
  await fits.user.click(cleanButton())
  expect(screen.getByRole('dialog', { name: tr.clean.confirmTitle })).toBeInTheDocument()
  expect(screen.queryByText(/Geri Dönüşüm Kutusu'nda yer/)).not.toBeInTheDocument()
  fits.unmount()

  const unknown = await ready({ 'suggestions.get': () => ({ ...SET, recycleBudgetBytes: null }) })
  await unknown.user.click(cleanButton())
  expect(screen.getByRole('dialog', { name: tr.clean.confirmTitle })).toBeInTheDocument()
  expect(screen.queryByText(/Geri Dönüşüm Kutusu'nda yer/)).not.toBeInTheDocument()
})

test('a bin_full skip is explained in Turkish', async () => {
  const { user, fake } = await ready()
  await user.click(cleanButton())
  await user.click(within(screen.getByRole('dialog', { name: tr.clean.confirmTitle })).getByRole('button', { name: tr.clean.confirm }))
  await waitFor(() => expect(within(hero()).getByText(tr.clean.running)).toBeInTheDocument())

  act(() => fake.emit('clean.done', { freedBytes: 0, cleaned: 0, skipped: [{ name: 'Postman', reason: 'bin_full' }] }))

  expect(
    screen.getByText('Postman — Geri Dönüşüm Kutusu dolu — önce kutuyu boşaltın ya da daha az öğe seçin'),
  ).toBeInTheDocument()
})

test('stale error reloads suggestions and shows a notice', async () => {
  let gets = 0
  const { user, fake } = await ready({
    'suggestions.get': () => (gets++ === 0 ? SET : { ...SET, generation: 2 }),
    'suggestions.clean': () => new BridgeError('stale', 'out of date'),
  })
  await user.click(categoryBox(LEFT))
  heroTotal('380,0 MB')
  await user.click(cleanButton())
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: tr.clean.confirm }))

  expect(await screen.findByText(tr.suggestions.stale)).toBeInTheDocument()
  expect(fake.callsTo('suggestions.get')).toBe(2)
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  // New generation: the selection starts again from the defaults.
  await waitFor(() => heroTotal('350,0 MB'))
  expect(cleanButton()).toBeEnabled()
})

test('recycle bin empties only after its own confirm; focus starts on Vazgeç', async () => {
  let gets = 0
  const { user, fake } = await ready({
    'suggestions.get': () => (gets++ === 0 ? SET : { ...SET, recycleBin: { bytes: 0, count: 0 } }),
  })
  const bin = screen.getByRole('region', { name: tr.recycleBin.title })
  expect(within(bin).getByText(tr.recycleBin.meta(3, 300 * MB))).toBeInTheDocument()
  heroTotal('350,0 MB') // never part of the hero total

  await user.click(within(bin).getByRole('button', { name: tr.recycleBin.action }))
  let dialog = screen.getByRole('dialog', { name: tr.recycleBin.confirmTitle })
  expect(within(dialog).getByText(tr.recycleBin.confirmBody(3, 300 * MB))).toBeInTheDocument()
  expect(within(dialog).getByRole('button', { name: tr.confirm.cancel })).toHaveFocus()
  await user.click(within(dialog).getByRole('button', { name: tr.confirm.cancel }))
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  expect(fake.callsTo('suggestions.emptyRecycleBin')).toBe(0)

  await user.click(within(bin).getByRole('button', { name: tr.recycleBin.action }))
  dialog = screen.getByRole('dialog', { name: tr.recycleBin.confirmTitle })
  await user.click(within(dialog).getByRole('button', { name: tr.recycleBin.action }))
  expect(await screen.findByText(tr.recycleBin.emptied)).toBeInTheDocument()
  expect(fake.callsTo('suggestions.emptyRecycleBin')).toBe(1)
  await waitFor(() => expect(within(bin).getByText(tr.recycleBin.isEmpty)).toBeInTheDocument())
  expect(within(bin).getByRole('button', { name: tr.recycleBin.action })).toBeDisabled()
})

test('a clean refused in the elevated copy\'s own window leaves the list as it was', async () => {
  const { user, fake } = await ready({
    'suggestions.clean': () => new BridgeError('not_confirmed', 'Not confirmed'),
  })
  await user.click(categoryBox(LEFT))
  await user.click(cleanButton())
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: tr.clean.confirm }))

  expect(await screen.findByText(tr.error.not_confirmed)).toBeInTheDocument()
  expect(fake.callsTo('suggestions.get')).toBe(1)
  expect(cleanButton()).toBeEnabled()
})

test('stale-file items are never pre-selected', async () => {
  const eager = item({
    id: 's',
    category: 'StaleFiles',
    name: 'movie.mkv',
    reason: 'StaleFile',
    defaultSelected: true,
    sizeBytes: 500 * MB,
  })
  const { user } = await ready({ 'suggestions.get': () => ({ ...SET, items: [POSTMAN, eager] }) })
  heroTotal('50,0 MB')
  expect(categoryBox(STALE)).not.toBeChecked()
  const panel = await review(user, STALE)
  expect(within(panel).getByRole('checkbox', { name: 'movie.mkv' })).not.toBeChecked()
})

test('selection resets when a new generation arrives with suggestions.ready', async () => {
  let generation = 1
  const { user, fake } = await ready({ 'suggestions.get': () => ({ ...SET, generation }) })
  await user.click(categoryBox(LEFT))
  heroTotal('380,0 MB')

  generation = 2
  act(() => fake.emit('suggestions.ready', { generation: 2 }))
  await waitFor(() => heroTotal('350,0 MB'))
  expect(fake.callsTo('suggestions.get')).toBe(2)
})

test('while suggestions are computing the hero says so; suggestions.ready loads them', async () => {
  let computing = true
  const { fake } = setup({ 'suggestions.get': () => (computing ? { computing: true } : SET) })
  await waitFor(() => expect(within(hero()).getByText(tr.suggestions.computing)).toBeInTheDocument())

  computing = false
  act(() => fake.emit('suggestions.ready', { generation: 1 }))
  expect(await screen.findByText(tr.suggestions.safeLabel)).toBeInTheDocument()
  heroTotal('350,0 MB')
})

test('with no suggestions on the host the home screen offers a rescan', async () => {
  const { user, onRescan } = setup({ 'suggestions.get': () => new BridgeError('no_scan', 'none') })
  await waitFor(() => expect(within(hero()).getByText(tr.suggestions.noneLabel)).toBeInTheDocument())
  await user.click(within(hero()).getByRole('button', { name: tr.suggestions.rescan }))
  expect(onRescan).toHaveBeenCalledTimes(1)
})

/** A host reply the test releases by hand. */
function deferred<T>() {
  let resolve!: (v: T) => void
  const promise = new Promise<T>((r) => (resolve = r))
  return { promise, resolve }
}

const SCANNING: ScanState = { phase: 'scanning', filesSeen: 10, bytesSeen: 2048 }

test('emptying the bin disables Yeniden tara until it finishes, then rescan works', async () => {
  const empty = deferred<{ emptied: boolean }>()
  const { user, fake, onRescan } = await ready({ 'suggestions.emptyRecycleBin': () => empty.promise })
  await user.click(cleanButton())
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: tr.clean.confirm }))
  act(() => fake.emit('clean.done', { freedBytes: 250 * MB, cleaned: 3, skipped: [] }))

  await user.click(screen.getByRole('button', { name: tr.recycleBin.actionLong }))
  const dialog = screen.getByRole('dialog', { name: tr.recycleBin.confirmTitle })
  expect(within(dialog).getByText(tr.recycleBin.confirmBodyAll)).toBeInTheDocument()
  await user.click(within(dialog).getByRole('button', { name: tr.recycleBin.action }))

  expect(screen.getByText(tr.recycleBin.emptying)).toBeInTheDocument()
  expect(screen.getByRole('button', { name: tr.suggestions.rescan })).toBeDisabled()
  expect(screen.getByRole('button', { name: tr.recycleBin.actionLong })).toBeDisabled()
  await user.click(screen.getByRole('button', { name: tr.suggestions.rescan }))
  expect(onRescan).not.toHaveBeenCalled()

  await act(async () => empty.resolve({ emptied: true }))
  expect(screen.queryByText(tr.recycleBin.emptying)).not.toBeInTheDocument()
  expect(screen.getByText(tr.recycleBin.emptied)).toBeInTheDocument()
  await user.click(screen.getByRole('button', { name: tr.suggestions.rescan }))
  expect(onRescan).toHaveBeenCalledTimes(1)
})

test('emptying the bin disables cleaning and a second empty', async () => {
  const empty = deferred<{ emptied: boolean }>()
  const { user } = await ready({ 'suggestions.emptyRecycleBin': () => empty.promise })
  const bin = screen.getByRole('region', { name: tr.recycleBin.title })
  await user.click(within(bin).getByRole('button', { name: tr.recycleBin.action }))
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: tr.recycleBin.action }))

  expect(screen.getByText(tr.recycleBin.emptying)).toBeInTheDocument()
  expect(cleanButton()).toBeDisabled()
  expect(within(bin).getByRole('button', { name: tr.recycleBin.action })).toBeDisabled()

  await act(async () => empty.resolve({ emptied: true }))
  await waitFor(() => expect(cleanButton()).toBeEnabled())
})

test('a scan.done without suggestions.ready still reloads the suggestions', async () => {
  const { setScan, fake } = setup({}, SCANNING)
  await waitFor(() => expect(fake.callsTo('suggestions.get')).toBe(1))
  setScan(DONE)
  expect(await screen.findByText(tr.suggestions.safeLabel)).toBeInTheDocument()
  expect(fake.callsTo('suggestions.get')).toBe(2)
})

test('a failed suggestions.get offers Tekrar dene', async () => {
  let fail = true
  const { user } = setup({ 'suggestions.get': () => (fail ? new BridgeError('internal', 'boom') : SET) })
  await waitFor(() => expect(within(hero()).getByText(tr.suggestions.loadFailed)).toBeInTheDocument())
  expect(within(hero()).getByText(tr.error.internal)).toBeInTheDocument()
  // The failure is announced once, by the alert; the hidden status line stays silent.
  expect(screen.getByRole('alert')).toHaveTextContent(tr.suggestions.loadFailed)
  expect(screen.queryAllByRole('status').filter((s) => s.textContent?.includes(tr.suggestions.loadFailed))).toHaveLength(0)
  fail = false
  await user.click(within(hero()).getByRole('button', { name: tr.suggestions.retry }))
  expect(await screen.findByText(tr.suggestions.safeLabel)).toBeInTheDocument()
})

test('a failed scan is one alert with retry, not also a status announcement', async () => {
  const { user, onRescan } = setup({}, { phase: 'failed', filesSeen: 0, bytesSeen: 0, error: 'disk gone' })
  const alert = await screen.findByRole('alert')
  expect(alert).toHaveTextContent(tr.suggestions.failedLabel)
  expect(alert).toHaveTextContent(tr.scan.failed('disk gone'))
  expect(screen.queryAllByRole('status').filter((s) => s.textContent?.includes(tr.suggestions.failedLabel))).toHaveLength(0)
  await user.click(within(alert).getByRole('button', { name: tr.suggestions.retry }))
  expect(onRescan).toHaveBeenCalledOnce()
})

test('a busy host shows the clean_busy message', async () => {
  const { user } = await ready({ 'suggestions.clean': () => new BridgeError('clean_busy', 'busy') })
  await user.click(cleanButton())
  await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: tr.clean.confirm }))
  expect(await screen.findByText(tr.error.clean_busy)).toBeInTheDocument()
  expect(await screen.findByText(tr.suggestions.safeLabel)).toBeInTheDocument()
})

test('renders page header title', async () => {
  await ready()
  const h1 = screen.getByRole('heading', { level: 1, name: tr.suggestions.heading })
  expect(h1.closest('header.page-header')).not.toBeNull()
  expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1)
})

test('the ready list offers a rescan in the header', async () => {
  const { user, onRescan } = await ready()
  await user.click(within(screen.getByRole('banner')).getByRole('button', { name: tr.suggestions.rescan }))
  expect(onRescan).toHaveBeenCalledTimes(1)
})

test('the confirm speaks only of what is selected: caches are deleted, leftovers go to the bin', async () => {
  const { user } = await ready()
  await user.click(categoryBox(LEFT)) // all
  await user.click(categoryBox(LEFT)) // none: only caches are left
  await user.click(cleanButton())
  let dialog = screen.getByRole('dialog', { name: tr.clean.confirmTitle })
  expect(within(dialog).getByText(/kalıcı silinir/)).toBeInTheDocument()
  expect(within(dialog).queryByText(/Geri Dönüşüm Kutusu/)).not.toBeInTheDocument()
  await user.click(within(dialog).getByRole('button', { name: tr.confirm.cancel }))

  await user.click(categoryBox(LEFT))
  await user.click(categoryBox(CACHE)) // none
  await user.click(cleanButton())
  dialog = screen.getByRole('dialog', { name: tr.clean.confirmTitle })
  expect(within(dialog).getByText(/Geri Dönüşüm Kutusu'na gider/)).toBeInTheDocument()
  expect(within(dialog).queryByText(/kalıcı silinir/)).not.toBeInTheDocument()
})

test('a running scan can be stopped; a stopped one offers a new scan', async () => {
  const { user, onCancelScan, onRescan, setScan } = setup({}, SCANNING)
  await user.click(within(hero()).getByRole('button', { name: tr.scan.cancel }))
  expect(onCancelScan).toHaveBeenCalledOnce()

  setScan({ phase: 'cancelled', filesSeen: 0, bytesSeen: 0 })
  expect(within(hero()).getByText(tr.scan.cancelled)).toBeInTheDocument()
  await user.click(within(hero()).getByRole('button', { name: tr.suggestions.rescan }))
  expect(onRescan).toHaveBeenCalledOnce()
})

test('the schedule offer comes after the cleaning summary and the categories', async () => {
  setup({ 'schedule.get': () => ({ offerVisible: true }) })
  const offer = await screen.findByText(tr.schedule.offerTitle)
  const hero = await screen.findByRole('region', { name: tr.suggestions.heroLabel })
  const categories = await screen.findByRole('region', { name: tr.suggestions.categoriesLabel })
  expect(hero.compareDocumentPosition(offer) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
  expect(categories.compareDocumentPosition(offer) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
})
