import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest'
import { BridgeError } from '../../bridge'
import type { UninstallApi } from '../../shell/useUninstall'
import { tr } from '../../strings/tr'
import { fakeBridge } from '../../testing/fakeBridge'
import { Apps } from './Apps'
import { APPS, app, idleUninstall, DISCORD, JAVA, listResult, MB, NOW, SEVENZIP, SPOTIFY, ZOOM } from './fixtures'
import { isUnused, sortApps } from './types'

// Only Date is faked: timers and promises stay real so userEvent and findBy* keep working.
beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(NOW)
})
afterEach(() => vi.useRealTimers())

function setup(
  apps = APPS,
  extra: Record<string, (p: any) => unknown> = {}, // eslint-disable-line @typescript-eslint/no-explicit-any
  opts: { elevated?: boolean; scanDoneCount?: number; elevateBlocked?: string | null } = {},
) {
  const fake = fakeBridge({
    'apps.list': () => listResult(apps, { elevated: opts.elevated ?? false }),
    'settings.get': () => ({ staleThresholdMonths: 6 }),
    'apps.openInExplorer': () => ({ opened: true }),
    ...extra,
  })
  const uninstall: UninstallApi = idleUninstall()
  const onElevate = vi.fn()
  const ui = (count: number) => (
    <Apps bridge={fake.bridge} uninstall={uninstall} elevateBlocked={opts.elevateBlocked ?? null} onElevate={onElevate} scanDoneCount={count} />
  )
  const view = render(ui(opts.scanDoneCount ?? 0))
  return {
    fake,
    uninstall,
    onElevate,
    user: userEvent.setup(),
    rerenderWith: (n: number) => view.rerender(ui(n)),
  }
}

const rows = () => within(screen.getByRole('list', { name: tr.apps.listLabel })).getAllByRole('listitem')
const rowNames = () => rows().map((r) => within(r).getByRole('button').getAttribute('data-name'))
const panel = () => screen.getByRole('complementary', { name: tr.apps.panelLabel })
async function select(user: ReturnType<typeof userEvent.setup>, name: string) {
  await user.click(await screen.findByRole('button', { name: new RegExp(`^${name}`) }))
}

describe('Apps screen', () => {
  test('renders header summary with the unused part', async () => {
    setup()
    expect(await screen.findByText(tr.apps.summary(6, 1, 6, 420 * MB))).toBeInTheDocument()
    expect(screen.getByText(/^6 program · 1'i 6 aydır açılmadı \(420,0 MB\)$/)).toBeInTheDocument()
  })

  test('header shows only the program count when none is unused (no total size)', async () => {
    setup([app('a', 'Alpha', { sizeBytes: 100 * MB }), app('b', 'Beta', { sizeBytes: 50 * MB }), app('c', 'Gamma', { sizeBytes: null })])
    expect(await screen.findByText(/^3 program$/)).toBeInTheDocument()
    expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1)
  })

  test('header sums only known sizes of unused programs and shows none when all are unknown', async () => {
    const old = '2025-01-01T09:00:00Z'
    setup([
      app('a', 'Alpha', { lastUsedOn: old, sizeBytes: 100 * MB }),
      app('b', 'Beta', { lastUsedOn: old, sizeBytes: 999 * MB, sizeSource: 'Unknown' }),
      app('c', 'Gamma', { lastUsedOn: old, sizeBytes: null, sizeSource: 'Unknown' }),
    ])
    expect(await screen.findByText(/^3 program · 3'ü 6 aydır açılmadı \(100,0 MB\)$/)).toBeInTheDocument()
  })

  test('header leaves out the size when no unused program has a known one (never 0 B)', async () => {
    const old = '2025-01-01T09:00:00Z'
    setup([
      app('b', 'Beta', { lastUsedOn: old, sizeBytes: 0, sizeSource: 'Unknown' }),
      app('c', 'Gamma', { lastUsedOn: old, sizeBytes: null, sizeSource: 'Unknown' }),
      app('d', 'Delta', { sizeBytes: 50 * MB, lastUsedOn: '2026-11-20T09:00:00Z' }),
    ])
    expect(await screen.findByText(/^3 program · 2'yi 6 aydır açılmadı$/)).toBeInTheDocument()
    expect(screen.queryByText(/0 B/)).not.toBeInTheDocument()
  })

  const PNG = (n: string) => `data:image/png;base64,${n}`
  const iconOf = (name: string) => screen.getByRole('button', { name: new RegExp(`^${name}`) }).querySelector('.ap-ico')!

  test('shows initials first then icons from apps.icons', async () => {
    let release!: () => void
    const gate = new Promise<void>((r) => (release = r))
    const { fake } = setup(APPS, {
      'apps.icons': () => gate.then(() => ({ icons: { discord: PNG('AAA') } })),
    })
    await screen.findByRole('list', { name: tr.apps.listLabel })
    expect(iconOf('Discord').tagName).toBe('SPAN')
    expect(iconOf('Discord')).toHaveTextContent('D')
    release()
    await waitFor(() => expect(iconOf('Discord').tagName).toBe('IMG'))
    expect(iconOf('Discord')).toHaveAttribute('src', PNG('AAA'))
    expect(iconOf('Discord')).toHaveAttribute('width', '30')
    expect(fake.calls).toContainEqual(['apps.icons', { generation: 1 }])
  })

  test('apps without icon keep initials', async () => {
    setup(APPS, { 'apps.icons': () => ({ icons: { discord: PNG('AAA') } }) })
    await waitFor(() => expect(iconOf('Discord').tagName).toBe('IMG'))
    expect(iconOf('Zoom').tagName).toBe('SPAN')
    expect(iconOf('Zoom')).toHaveTextContent('Z')
  })

  test('drops icons for a stale generation', async () => {
    const { fake } = setup(APPS, {
      'apps.icons': () => new BridgeError('stale', 'x'),
    })
    await waitFor(() => expect(fake.callsTo('apps.icons')).toBe(1))
    await new Promise((r) => setTimeout(r, 20))
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(iconOf('Discord').tagName).toBe('SPAN')
  })

  test('an older icons answer is not applied after a newer list loaded', async () => {
    let n = 0
    let releaseOld!: () => void
    const old = new Promise<void>((r) => (releaseOld = r))
    const { rerenderWith, fake } = setup(APPS, {
      'apps.list': () => listResult(APPS, { generation: ++n }),
      'apps.icons': (p: { generation: number }) => (p.generation === 1 ? old.then(() => ({ icons: { discord: PNG('OLD') } })) : { icons: {} }),
    })
    await screen.findByRole('list', { name: tr.apps.listLabel })
    rerenderWith(1)
    await waitFor(() => expect(fake.callsTo('apps.icons')).toBe(2))
    releaseOld()
    await new Promise((r) => setTimeout(r, 20))
    expect(iconOf('Discord').tagName).toBe('SPAN')
  })

  test('panel and uninstall flow show the large icon', async () => {
    const { user } = setup(APPS, {
      'apps.icons': () => ({ icons: { discord: PNG('AAA') } }),
    })
    await select(user, 'Discord')
    await waitFor(() => expect(panel().querySelector('img.ap-ico.large')).toHaveAttribute('width', '48'))

    const fake = fakeBridge({
      'apps.list': () => listResult(APPS),
      'settings.get': () => ({ staleThresholdMonths: 6 }),
      'apps.icons': () => ({ icons: { discord: PNG('AAA') } }),
    })
    const flow: UninstallApi = {
      ...idleUninstall(),
      state: { phase: 'confirm', app: DISCORD },
    }
    const { container } = render(<Apps bridge={fake.bridge} uninstall={flow} elevateBlocked={null} onElevate={vi.fn()} scanDoneCount={0} />)
    await waitFor(() => expect(container.querySelector('img.ap-ico.large')).toHaveAttribute('src', PNG('AAA')))
  })

  test('search ignores the Turkish dotted and dotless i', async () => {
    const { user } = setup([app('a', 'İŞLEM Aracı'), app('b', 'INTEL Driver'), app('c', 'Zoom')])
    const search = await screen.findByRole('searchbox', { name: tr.apps.searchLabel })
    await user.type(search, 'işlem araci')
    expect(rowNames()).toEqual(['İŞLEM Aracı'])
    await user.clear(search)
    await user.type(search, 'ıntel')
    expect(rowNames()).toEqual(['INTEL Driver'])
  })

  test('search filters by name and publisher', async () => {
    const { user } = setup()
    const search = await screen.findByRole('searchbox', {
      name: tr.apps.searchLabel,
    })
    await user.type(search, 'disc')
    expect(rowNames()).toEqual(['Discord'])
    await user.clear(search)
    await user.type(search, 'spotify ab')
    expect(rowNames()).toEqual(['Spotify'])
    await user.clear(search)
    await user.type(search, 'zzz')
    expect(screen.getByText(tr.apps.noMatch)).toBeInTheDocument()
  })

  test('sort chips reorder', async () => {
    const { user } = setup()
    await screen.findByRole('list', { name: tr.apps.listLabel })
    expect(rowNames()[0]).toBe('Discord')
    await user.click(screen.getByRole('button', { name: tr.apps.sort.lastUsed }))
    // Oldest first, unknown (Java) last.
    expect(rowNames()[0]).toBe('Zoom')
    expect(rowNames().at(-1)).toBe('Java 11 (JDK)')
    await user.click(screen.getByRole('button', { name: tr.apps.sort.installed }))
    expect(rowNames()[0]).toBe('Spotify')
    await user.click(screen.getByRole('button', { name: tr.apps.sort.size }))
    expect(rowNames()[0]).toBe('Discord')
  })

  test('filter unused and store', async () => {
    const { user } = setup()
    await screen.findByRole('list', { name: tr.apps.listLabel })
    await user.click(screen.getByRole('button', { name: tr.apps.filter.unused(6) }))
    expect(rowNames()).toEqual(['Zoom'])
    await user.click(screen.getByRole('button', { name: tr.apps.filter.store }))
    expect(rowNames()).toEqual(['Spotify'])
    await user.click(screen.getByRole('button', { name: tr.apps.filter.all }))
    expect(rowNames()).toHaveLength(6)
  })

  test('selecting a row shows panel details', async () => {
    const { user } = setup()
    await select(user, 'Zoom')
    const p = within(panel())
    expect(p.getByRole('heading', { name: 'Zoom' })).toBeInTheDocument()
    expect(p.getByText('Tahmini')).toBeInTheDocument()
    expect(p.getByText('420,0 MB')).toBeInTheDocument()
    expect(p.getByText(tr.apps.age({ kind: 'months', months: 8 }))).toBeInTheDocument()
    expect(p.getByText('15.01.2024')).toBeInTheDocument()
    expect(p.getByText('6.2.0')).toBeInTheDocument()
    expect(p.getByText(ZOOM.installFolder!)).toBeInTheDocument()
    expect(p.getByText(tr.apps.installKind.User)).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: new RegExp('^Discord') }))
    expect(within(panel()).getByText('Ölçüldü')).toBeInTheDocument()
  })

  test('panel shows also-registered names', async () => {
    const { user } = setup([
      app('fc', 'EA SPORTS FC 27', {
        alsoRegisteredAs: [
          { name: 'FC 27', kind: 'Classic' },
          { name: 'FC 27 Shell', kind: 'Store' },
        ],
      }),
      app('z', 'Zoom'),
    ])
    await select(user, 'EA SPORTS FC 27')
    expect(tr.apps.alsoRegisteredAs).toBe('Ayrıca şu adla kayıtlı:')
    const list = within(panel()).getByRole('list', { name: tr.apps.alsoRegisteredAs })
    expect(within(list).getAllByRole('listitem').map((li) => li.textContent)).toEqual(['FC 27', 'FC 27 Shell · Store'])

    await select(user, 'Zoom')
    expect(within(panel()).queryByText(tr.apps.alsoRegisteredAs)).not.toBeInTheDocument()
  })

  test('unknown size shows bilinmiyor', async () => {
    const { user } = setup([
      app('r6', 'Rainbow Six Siege', { sizeBytes: null, sizeSource: 'Unknown' }),
      app('paint', 'Paint', { sizeBytes: 0, sizeSource: 'Unknown', kind: 'Store' }),
      app('z', 'Zoom', { sizeBytes: 0, sizeSource: 'Measured' }),
    ])
    await screen.findByRole('button', { name: /^Rainbow Six Siege/ })
    const sizeOf = (name: string) =>
      rows().find((r) => within(r).getByRole('button').getAttribute('data-name') === name)!.querySelector('.ap-size')!.textContent
    expect(tr.apps.unknown).toBe('bilinmiyor')
    expect(sizeOf('Rainbow Six Siege')).toBe('bilinmiyor')
    expect(sizeOf('Paint')).toBe('bilinmiyor') // never "0 B" for a size nobody measured
    expect(sizeOf('Zoom')).toBe('0 B') // a measured empty folder stays 0 B

    await select(user, 'Paint')
    expect(within(panel()).getByText(tr.apps.sizeSource.Unknown)).toBeInTheDocument()
    expect(within(panel()).queryByText('0 B')).not.toBeInTheDocument()
  })

  test('protected app panel shows warning with dependents', async () => {
    const { user } = setup()
    await select(user, 'Java 11')
    const p = within(panel())
    expect(p.getByText('JAVA_HOME')).toBeInTheDocument()
    expect(p.getByText('PATH')).toBeInTheDocument()
    expect(p.getByText(tr.apps.olderVersionHint)).toBeInTheDocument()
    expect(p.getByText(tr.apps.unknown)).toBeInTheDocument() // last used unknown
    // Still uninstallable, with the confirmation to come.
    expect(p.getByRole('button', { name: tr.apps.uninstall })).toBeInTheDocument()
  })

  test('uninstall button begins the flow for that app', async () => {
    const { user, uninstall } = setup()
    await select(user, 'Discord')
    await user.click(within(panel()).getByRole('button', { name: tr.apps.uninstall }))
    expect(uninstall.begin).toHaveBeenCalledWith(DISCORD)
  })

  test('machine app not elevated shows elevate button instead of uninstall', async () => {
    const { user, onElevate } = setup()
    await select(user, '7-Zip')
    const p = within(panel())
    expect(p.queryByRole('button', { name: tr.apps.uninstall })).not.toBeInTheDocument()
    await user.click(p.getByRole('button', { name: tr.apps.elevate }))
    expect(onElevate).toHaveBeenCalledOnce()
  })

  test('elevate button disabled with explanation when canElevate false', async () => {
    // F1 (R27): every restart-as-administrator entry point, not only the sidebar's.
    const { user, onElevate } = setup(APPS, {}, { elevateBlocked: tr.shell.elevateUnavailable })
    await select(user, '7-Zip')
    const btn = within(panel()).getByRole('button', { name: tr.apps.elevate })
    expect(btn).toBeDisabled()
    expect(btn).toHaveAccessibleDescription(tr.shell.elevateUnavailable)
    expect(within(panel()).getByText(tr.shell.elevateUnavailable)).toBeInTheDocument()
    await user.click(btn)
    expect(onElevate).not.toHaveBeenCalled()
  })

  test('no uninstaller shows text, no button', async () => {
    const { user } = setup([
      app('x', 'Odd Tool', {
        canUninstall: false,
        blockedReason: 'NoUninstaller',
      }),
    ])
    await select(user, 'Odd Tool')
    const p = within(panel())
    expect(p.getByText(tr.apps.blocked.NoUninstaller)).toBeInTheDocument()
    expect(p.queryByRole('button', { name: tr.apps.uninstall })).not.toBeInTheDocument()
    expect(p.queryByRole('button', { name: tr.apps.elevate })).not.toBeInTheDocument()
  })

  test('other account shows text', async () => {
    const { user } = setup([
      app('x', 'Their App', {
        canUninstall: false,
        blockedReason: 'OtherAccount',
      }),
    ])
    await select(user, 'Their App')
    const p = within(panel())
    expect(p.getByText(tr.apps.blocked.OtherAccount)).toBeInTheDocument()
    expect(p.queryByRole('button', { name: tr.apps.uninstall })).not.toBeInTheDocument()
  })

  test('self shows text and cannot be uninstalled', async () => {
    const { user } = setup([app('x', 'Spruce', { canUninstall: false, blockedReason: 'Self' })])
    await select(user, 'Spruce')
    const p = within(panel())
    expect(p.getByText(tr.apps.blocked.Self)).toBeInTheDocument()
    expect(tr.apps.blocked.Self).toBe("Spruce kendini kaldıramaz; Windows Ayarlar > Uygulamalar'dan kaldır.")
    expect(p.queryByRole('button', { name: tr.apps.uninstall })).not.toBeInTheDocument()
    expect(p.queryByRole('button', { name: tr.apps.elevate })).not.toBeInTheDocument()
  })

  test('opens the install folder in Explorer', async () => {
    const { user, fake } = setup()
    await select(user, 'Discord')
    await user.click(within(panel()).getByRole('button', { name: tr.apps.openInExplorer }))
    expect(fake.calls).toContainEqual(['apps.openInExplorer', { id: 'discord' }])
  })

  test('stale error reloads list', async () => {
    const { user, fake } = setup(APPS, {
      'apps.openInExplorer': () => new BridgeError('stale', 'x'),
    })
    await select(user, 'Discord')
    expect(fake.callsTo('apps.list')).toBe(1)
    await user.click(within(panel()).getByRole('button', { name: tr.apps.openInExplorer }))
    await waitFor(() => expect(fake.callsTo('apps.list')).toBe(2))
  })

  test('reloads when a scan finishes', async () => {
    const { fake, rerenderWith } = setup()
    await screen.findByRole('list', { name: tr.apps.listLabel })
    rerenderWith(1)
    await waitFor(() => expect(fake.callsTo('apps.list')).toBe(2))
  })

  test('a scan finishing during an uninstall reloads only once the flow is back to idle', async () => {
    const fake = fakeBridge({
      'apps.list': () => listResult(APPS),
      'settings.get': () => ({ staleThresholdMonths: 6 }),
    })
    const idle = idleUninstall()
    const running: UninstallApi = {
      ...idleUninstall(),
      state: {
        phase: 'running',
        app: DISCORD,
        sessionId: 's1',
        step: 'Uninstaller',
      },
    }
    const ui = (u: UninstallApi, n: number) => <Apps bridge={fake.bridge} uninstall={u} elevateBlocked={null} onElevate={vi.fn()} scanDoneCount={n} />
    const view = render(ui(idle, 0))
    await screen.findByRole('list', { name: tr.apps.listLabel })

    view.rerender(ui(running, 0))
    view.rerender(ui(running, 1))
    await new Promise((r) => setTimeout(r, 50))
    expect(fake.callsTo('apps.list')).toBe(1)

    view.rerender(ui(idle, 1))
    await waitFor(() => expect(fake.callsTo('apps.list')).toBe(2))
    await new Promise((r) => setTimeout(r, 50))
    expect(fake.callsTo('apps.list')).toBe(2)
  })

  test('shows an error with retry when the list fails', async () => {
    let fail = true
    const { user, fake } = setup(APPS, {
      'apps.list': () => (fail ? new BridgeError('internal', 'x') : listResult()),
    })
    expect(await screen.findByRole('alert')).toHaveTextContent(tr.apps.loadFailed)
    fail = false
    await user.click(screen.getByRole('button', { name: tr.apps.retry }))
    expect(await screen.findByRole('list', { name: tr.apps.listLabel })).toBeInTheDocument()
    expect(fake.callsTo('apps.list')).toBe(2)
  })

  test('back button clears the selection', async () => {
    const { user } = setup()
    await select(user, 'Discord')
    await user.click(within(panel()).getByRole('button', { name: tr.apps.back }))
    expect(within(panel()).getByText(tr.apps.panelEmpty)).toBeInTheDocument()
  })
})

describe('narrow overlay', () => {
  const realMatchMedia = window.matchMedia
  beforeEach(() => {
    window.matchMedia = ((q: string) => ({
      matches: true,
      media: q,
      addEventListener() {},
      removeEventListener() {},
    })) as unknown as typeof window.matchMedia
  })
  afterEach(() => {
    window.matchMedia = realMatchMedia
  })

  test('focus moves to the panel heading on open and back to the row on Listeye dön', async () => {
    const { user } = setup()
    await select(user, 'Discord')
    expect(within(panel()).getByRole('heading', { name: 'Discord' })).toHaveFocus()
    await user.click(within(panel()).getByRole('button', { name: tr.apps.back }))
    expect(screen.getByRole('button', { name: new RegExp('^Discord') })).toHaveFocus()
    expect(within(panel()).getByText(tr.apps.panelEmpty)).toBeInTheDocument()
  })

  test('Escape closes the panel and returns focus to the row', async () => {
    const { user } = setup()
    await select(user, 'Zoom')
    await user.keyboard('{Escape}')
    expect(screen.getByRole('button', { name: new RegExp('^Zoom') })).toHaveFocus()
    expect(within(panel()).getByText(tr.apps.panelEmpty)).toBeInTheDocument()
  })
})

describe('sortApps / isUnused', () => {
  test('orders by key with unknowns last', () => {
    expect(sortApps(APPS, 'size').map((a) => a.id)).toEqual(['discord', 'zoom', 'postman', 'java11', 'spotify', '7zip'])
    expect(sortApps(APPS, 'lastUsed').map((a) => a.id)).toEqual(['zoom', '7zip', 'discord', 'postman', 'spotify', 'java11'])
    expect(sortApps(APPS, 'installed').map((a) => a.id)).toEqual(['spotify', 'discord', '7zip', 'postman', 'zoom', 'java11'])
    expect(sortApps([SPOTIFY, JAVA, DISCORD], 'lastUsed').at(-1)).toBe(JAVA)
  })

  test('unknown last use is never unused', () => {
    expect(isUnused(JAVA, 6, NOW)).toBe(false)
    expect(isUnused(ZOOM, 6, NOW)).toBe(true)
    expect(isUnused(ZOOM, 12, NOW)).toBe(false)
    expect(isUnused(SEVENZIP, 6, NOW)).toBe(false)
  })
})
