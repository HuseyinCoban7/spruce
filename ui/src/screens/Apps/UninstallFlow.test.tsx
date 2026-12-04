import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { describe, expect, test } from 'vitest'
import { BridgeError } from '../../bridge'
import { useUninstall } from '../../shell/useUninstall'
import { tr } from '../../strings/tr'
import { fakeBridge } from '../../testing/fakeBridge'
import { Apps } from './Apps'
import { DISCORD, JAVA, leftover, LEFTOVERS, listResult, MB } from './fixtures'

function setup(extra: Record<string, (p: any) => unknown> = {}, opts: { elevated?: boolean; pending?: boolean; elevateBlocked?: string | null } = {}) { // eslint-disable-line @typescript-eslint/no-explicit-any
  const fake = fakeBridge({
    'apps.list': () =>
      listResult([DISCORD, JAVA], {
        elevated: opts.elevated ?? false,
        pending: opts.pending ? [{ sessionId: 'p1', name: 'Zoom', step: 'Ready' }] : [],
      }),
    'settings.get': () => ({ staleThresholdMonths: 6 }),
    'apps.uninstall': () => ({ sessionId: 's1' }),
    'apps.stopWaiting': () => ({}),
    'apps.leftovers': () => ({ items: LEFTOVERS, budgetBytes: null }),
    'apps.cleanLeftovers': () => ({}),
    'apps.dismiss': () => ({}),
    'apps.openBackupFolder': () => ({ opened: true }),
    'apps.openLeftoverInExplorer': () => ({ opened: true }),
    ...extra,
  })
  let elevates = 0
  function Host() {
    const uninstall = useUninstall(fake.bridge)
    const [shown, setShown] = useState(true)
    return (
      <>
        <button onClick={() => setShown((s) => !s)}>toggle</button>
        {shown && <Apps bridge={fake.bridge} uninstall={uninstall} elevateBlocked={opts.elevateBlocked ?? null} onElevate={() => elevates++} scanDoneCount={0} />}
      </>
    )
  }
  render(<Host />)
  return { fake, user: userEvent.setup(), elevates: () => elevates }
}

async function openConfirm(user: ReturnType<typeof userEvent.setup>, name = 'Discord') {
  await user.click(await screen.findByRole('button', { name: new RegExp(`^${name}`) }))
  await user.click(screen.getByRole('button', { name: tr.apps.uninstall }))
}

async function toLeftovers(h: ReturnType<typeof setup>) {
  await openConfirm(h.user)
  await h.user.click(screen.getByRole('button', { name: tr.uninstall.start }))
  act(() => h.fake.emit('uninstall.done', { sessionId: 's1', outcome: 'Removed', rebootPending: false }))
  await screen.findByRole('heading', { name: tr.uninstall.leftoversTitle('Discord') })
}

const row = (name: string) => screen.getByRole('checkbox', { name })

describe('uninstall flow', () => {
  test('confirm step shows three lines and protected checkbox gates start', async () => {
    const h = setup()
    await openConfirm(h.user, 'Java')
    expect(screen.getByRole('heading', { name: tr.uninstall.confirmTitle('Java 11 (JDK)') })).toHaveFocus()
    for (const l of tr.uninstall.confirmLines) expect(screen.getByText(l)).toBeInTheDocument()
    const start = screen.getByRole('button', { name: tr.uninstall.start })
    expect(start).toBeDisabled()
    await h.user.click(screen.getByRole('checkbox', { name: tr.uninstall.protectedAck }))
    expect(start).toBeEnabled()
    await h.user.click(start)
    await waitFor(() => expect(h.fake.calls).toContainEqual(['apps.uninstall', { id: 'java11', acknowledgedProtected: true }]))
  })

  test('cancel returns to the list', async () => {
    const h = setup()
    await openConfirm(h.user)
    await h.user.click(screen.getByRole('button', { name: tr.uninstall.cancel }))
    expect(await screen.findByRole('list', { name: tr.apps.listLabel })).toBeInTheDocument()
  })

  test('a refused start shows the error and stays in confirm', async () => {
    const h = setup({ 'apps.uninstall': () => new BridgeError('uninstall_busy', 'x') })
    await openConfirm(h.user)
    await h.user.click(screen.getByRole('button', { name: tr.uninstall.start }))
    expect(await screen.findByRole('alert')).toHaveTextContent(tr.error.uninstall_busy)
    expect(screen.getByRole('button', { name: tr.uninstall.start })).toBeEnabled()
  })

  test('running step shows stop waiting', async () => {
    const h = setup()
    await openConfirm(h.user)
    await h.user.click(screen.getByRole('button', { name: tr.uninstall.start }))
    const stop = await screen.findByRole('button', { name: tr.uninstall.stopWaiting })
    expect(screen.getByRole('heading', { name: tr.uninstall.runningTitle })).toHaveFocus()
    await h.user.click(stop)
    expect(h.fake.calls).toContainEqual(['apps.stopWaiting', { sessionId: 's1' }])
    act(() => h.fake.emit('uninstall.step', { sessionId: 's1', step: 'Scanning' }))
    expect(screen.getByRole('heading', { name: tr.uninstall.scanning })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: tr.uninstall.stopWaiting })).not.toBeInTheDocument()
  })

  test('still installed shows nothing deleted message', async () => {
    const h = setup()
    await openConfirm(h.user)
    await h.user.click(screen.getByRole('button', { name: tr.uninstall.start }))
    await screen.findByRole('button', { name: tr.uninstall.stopWaiting })
    act(() => h.fake.emit('uninstall.done', { sessionId: 's1', outcome: 'StillInstalled', rebootPending: false }))
    expect(screen.getByText('Discord hâlâ kurulu, hiçbir şey silinmedi.')).toBeInTheDocument()
    expect(h.fake.callsTo('apps.leftovers')).toBe(0)
    await h.user.click(screen.getByRole('button', { name: tr.uninstall.backToList }))
    await waitFor(() => expect(h.fake.callsTo('apps.list')).toBe(2))
    expect(await screen.findByRole('list', { name: tr.apps.listLabel })).toBeInTheDocument()
  })

  test('flow survives hiding the screen', async () => {
    const h = setup()
    await openConfirm(h.user)
    await h.user.click(screen.getByRole('button', { name: 'toggle' }))
    await h.user.click(screen.getByRole('button', { name: 'toggle' }))
    expect(screen.getByRole('heading', { name: tr.uninstall.confirmTitle('Discord') })).toBeInTheDocument()
  })
})

describe('leftover review', () => {
  test('leftovers grouped with labels and defaults', async () => {
    const h = setup()
    await toLeftovers(h)
    expect(screen.getAllByRole('heading', { level: 3 }).map((e) => e.textContent)).toEqual([
      tr.uninstall.groups.Files,
      tr.uninstall.groups.Registry,
      tr.uninstall.groups.Other,
    ])
    expect(row('Discord')).toBeChecked()
    expect(row('Cache')).toBeChecked()
    expect(row('discord (ayarlar)')).not.toBeChecked()
    expect(row('Discord Inc')).not.toBeChecked()
    expect(row('Electron')).toBeDisabled()
    expect(row('DiscordUpdater')).toBeDisabled()
    expect(screen.getByText(tr.uninstall.labels.Suspicious)).toBeInTheDocument()
    expect(screen.getByText(tr.uninstall.notes.user_data)).toBeInTheDocument()
    expect(screen.getByText(`Seçili: 4 öğe · 1,2 GB · ${tr.uninstall.selectedHint}`)).toBeInTheDocument()
    await h.user.click(row('Cache'))
    expect(screen.getByText(/^Seçili: 3 öğe/)).toBeInTheDocument()
  })

  test('admin rows show elevate button', async () => {
    const h = setup()
    await toLeftovers(h)
    await h.user.click(screen.getByRole('button', { name: tr.review.restartElevated }))
    expect(h.elevates()).toBe(1)
  })

  test('admin rows: elevate button disabled with explanation when canElevate false', async () => {
    const h = setup({}, { elevateBlocked: tr.shell.elevateUnavailable })
    await toLeftovers(h)
    const btn = screen.getByRole('button', { name: tr.review.restartElevated })
    expect(btn).toBeDisabled()
    expect(btn).toHaveAccessibleDescription(tr.shell.elevateUnavailable)
    await h.user.click(btn)
    expect(h.elevates()).toBe(0)
  })

  test('elevated app can tick admin rows and has no elevate button', async () => {
    const h = setup({}, { elevated: true })
    await toLeftovers(h)
    expect(screen.queryByRole('button', { name: tr.review.restartElevated })).not.toBeInTheDocument()
    expect(row('DiscordUpdater')).toBeEnabled()
  })

  test('budget warning when selection exceeds budget', async () => {
    const h = setup({ 'apps.leftovers': () => ({ items: LEFTOVERS, budgetBytes: 100 * MB }) })
    await toLeftovers(h)
    expect(screen.getByRole('alert')).toHaveTextContent(tr.clean.binFullWarning(1250 * MB, 100 * MB))
  })

  test('clean sends only ticked ids', async () => {
    const h = setup()
    await toLeftovers(h)
    await h.user.click(screen.getByRole('button', { name: tr.uninstall.cleanSelected }))
    expect(h.fake.calls).toContainEqual(['apps.cleanLeftovers', { sessionId: 's1', ids: ['f1', 'f2', 'r1', 'o1'], personalConfirmed: false }])
    expect(await screen.findByRole('heading', { name: tr.uninstall.cleaningTitle })).toBeInTheDocument()
  })

  test('personal folder selected asks extra confirm', async () => {
    const items = [leftover('p1', 'Belgelerim', { isPersonalFolder: true, label: 'Personal', defaultSelected: false })]
    const h = setup({ 'apps.leftovers': () => ({ items, budgetBytes: null }) })
    await toLeftovers(h)
    await h.user.click(row('Belgelerim'))
    await h.user.click(screen.getByRole('button', { name: tr.uninstall.cleanSelected }))
    expect(h.fake.callsTo('apps.cleanLeftovers')).toBe(0)
    const dialog = screen.getByRole('dialog', { name: tr.uninstall.personalConfirmTitle })
    await h.user.click(within(dialog).getByRole('button', { name: tr.uninstall.personalConfirm }))
    expect(h.fake.calls).toContainEqual(['apps.cleanLeftovers', { sessionId: 's1', ids: ['p1'], personalConfirmed: true }])
  })

  test('cancelling the personal-folder dialog sends nothing', async () => {
    const items = [leftover('p1', 'Belgelerim', { isPersonalFolder: true, label: 'Personal', defaultSelected: false })]
    const h = setup({ 'apps.leftovers': () => ({ items, budgetBytes: null }) })
    await toLeftovers(h)
    await h.user.click(row('Belgelerim'))
    await h.user.click(screen.getByRole('button', { name: tr.uninstall.cleanSelected }))
    await h.user.click(within(screen.getByRole('dialog')).getByRole('button', { name: tr.confirm.cancel }))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(h.fake.callsTo('apps.cleanLeftovers')).toBe(0)
  })

  test('never pre-ticks personal, suspicious, protected or admin rows, whatever the host says', async () => {
    const items = [
      leftover('a', 'Kesin'),
      leftover('b', 'Kisisel', { label: 'Personal', defaultSelected: true }),
      leftover('c', 'Supheli', { label: 'Suspicious', defaultSelected: true }),
      leftover('d', 'Korunan', { label: 'Protected', defaultSelected: true }),
      leftover('e', 'Yonetici', { requiresAdmin: true, defaultSelected: true }),
    ]
    const h = setup({ 'apps.leftovers': () => ({ items, budgetBytes: null }) })
    await toLeftovers(h)
    expect(row('Kesin')).toBeChecked()
    for (const n of ['Kisisel', 'Supheli']) expect(row(n)).not.toBeChecked()
    expect(row('Korunan')).toBeDisabled()
    expect(row('Korunan')).not.toBeChecked()
    expect(row('Yonetici')).not.toBeChecked()
    await h.user.click(screen.getByRole('button', { name: tr.uninstall.cleanSelected }))
    expect(h.fake.calls).toContainEqual(['apps.cleanLeftovers', { sessionId: 's1', ids: ['a'], personalConfirmed: false }])
  })

  test('a protected row stays locked even when the host marks it selectable', async () => {
    const items = [leftover('d', 'Korunan', { label: 'Protected', selectable: true })]
    const h = setup({ 'apps.leftovers': () => ({ items, budgetBytes: null }) })
    await toLeftovers(h)
    expect(row('Korunan')).toBeDisabled()
  })

  test('unreadable list after removal offers retry', async () => {
    let fail = true
    const h = setup({ 'apps.leftovers': () => (fail ? new BridgeError('internal', 'x') : { items: LEFTOVERS, budgetBytes: null }) })
    await openConfirm(h.user)
    await h.user.click(screen.getByRole('button', { name: tr.uninstall.start }))
    await screen.findByRole('button', { name: tr.uninstall.stopWaiting })
    act(() => h.fake.emit('uninstall.done', { sessionId: 's1', outcome: 'Removed', rebootPending: false }))
    expect(await screen.findByText(tr.uninstall.leftoversUnreadable('Discord'))).toBeInTheDocument()
    expect(screen.getByRole('listitem', { current: 'step' })).toHaveTextContent(tr.uninstall.steps[2])
    fail = false
    await h.user.click(screen.getByRole('button', { name: tr.uninstall.retry }))
    expect(await screen.findByRole('heading', { name: tr.uninstall.leftoversTitle('Discord') })).toBeInTheDocument()
  })

  test('unknown outcome and kind render a fallback instead of throwing', async () => {
    const items = [leftover('x', 'Garip', { kind: 'Weird' as never, label: 'Odd' as never, sizeBytes: null, selectable: false })]
    const h = setup({ 'apps.leftovers': () => ({ items, budgetBytes: null }) })
    await toLeftovers(h)
    expect(screen.getByText('Garip')).toBeInTheDocument()
  })

  test('unknown outcome ends with the generic message', async () => {
    const h = setup()
    await openConfirm(h.user)
    await h.user.click(screen.getByRole('button', { name: tr.uninstall.start }))
    await screen.findByRole('button', { name: tr.uninstall.stopWaiting })
    act(() => h.fake.emit('uninstall.done', { sessionId: 's1', outcome: 'Surprise', rebootPending: false }))
    expect(screen.getByText(tr.uninstall.ended.Failed('Discord'))).toBeInTheDocument()
  })

  test('a rejected clean returns to the list with the error and keeps ticks', async () => {
    const h = setup({ 'apps.cleanLeftovers': () => new BridgeError('clean_busy', 'x') })
    await toLeftovers(h)
    await h.user.click(row('discord (ayarlar)'))
    await h.user.click(screen.getByRole('button', { name: tr.uninstall.cleanSelected }))
    expect(await screen.findByRole('alert')).toHaveTextContent(tr.error.clean_busy)
    expect(row('discord (ayarlar)')).toBeChecked()
  })

  test('result shows cleaned, backed up, skipped reasons and kept', async () => {
    const h = setup()
    await toLeftovers(h)
    await h.user.click(screen.getByRole('button', { name: tr.uninstall.cleanSelected }))
    act(() =>
      h.fake.emit('leftovers.done', {
        recycledBytes: 1.2 * 1024 ** 3,
        cleaned: 4,
        backedUp: 2,
        skipped: [
          { id: 'f2', name: 'Cache', reason: 'bin_full' },
          { id: 'o2', name: 'DiscordUpdater', reason: 'running' },
          { id: 'f1', name: 'Discord', reason: 'too_large' },
        ],
        kept: [{ name: 'discord (ayarlar)', sizeBytes: 38 * MB }],
      }),
    )
    expect(await screen.findByRole('heading', { name: tr.uninstall.resultTitle('Discord') })).toHaveFocus()
    expect(screen.getByText(/4 öğe temizlendi, 2 registry öğesi yedeklenip silindi/)).toBeInTheDocument()
    expect(screen.getByText(new RegExp(tr.clean.skipReasons.bin_full))).toBeInTheDocument()
    expect(screen.getByText(new RegExp(tr.clean.skipReasons.running))).toBeInTheDocument()
    expect(screen.getByText(/discord \(ayarlar\) 38,0 MB/)).toBeInTheDocument()
    await h.user.click(screen.getByRole('button', { name: tr.uninstall.openBackup }))
    expect(h.fake.calls).toContainEqual(['apps.openBackupFolder', { sessionId: 's1' }])
  })

  test('too large skipped item offers explorer', async () => {
    const h = setup()
    await toLeftovers(h)
    await h.user.click(screen.getByRole('button', { name: tr.uninstall.cleanSelected }))
    act(() =>
      h.fake.emit('leftovers.done', {
        recycledBytes: 0,
        cleaned: 0,
        backedUp: 0,
        skipped: [{ id: 'f1', name: 'Discord', reason: 'too_large' }],
        kept: [],
      }),
    )
    await h.user.click(await screen.findByRole('button', { name: tr.actions.forItem(tr.actions.explorer, 'Discord') }))
    expect(h.fake.calls).toContainEqual(['apps.openLeftoverInExplorer', { sessionId: 's1', id: 'f1' }])
  })
})

describe('pending sessions', () => {
  test('pending banner opens leftovers and forget dismisses', async () => {
    const h = setup({}, { pending: true })
    const banner = await screen.findByRole('region', { name: tr.apps.pendingLabel })
    expect(within(banner).getByText(tr.apps.pending('Zoom'))).toBeInTheDocument()
    await h.user.click(within(banner).getByRole('button', { name: tr.apps.pendingForgetFor('Zoom') }))
    expect(h.fake.calls).toContainEqual(['apps.dismiss', { sessionId: 'p1' }])
    await waitFor(() => expect(h.fake.callsTo('apps.list')).toBe(2))
    await h.user.click(within(banner).getByRole('button', { name: tr.apps.pendingReviewFor('Zoom') }))
    expect(h.fake.calls).toContainEqual(['apps.leftovers', { sessionId: 'p1' }])
    expect(await screen.findByRole('heading', { name: tr.uninstall.leftoversTitle('Zoom') })).toBeInTheDocument()
  })

  test('a stale pending session shows the error and reloads', async () => {
    const h = setup({ 'apps.leftovers': () => new BridgeError('stale', 'x') }, { pending: true })
    await h.user.click(await screen.findByRole('button', { name: tr.apps.pendingReviewFor('Zoom') }))
    expect(await screen.findByRole('alert')).toHaveTextContent(tr.uninstall.staleSession)
    await waitFor(() => expect(h.fake.callsTo('apps.list')).toBe(2))
  })
})
