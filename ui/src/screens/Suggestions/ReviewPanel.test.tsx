import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test, vi } from 'vitest'
import { tr } from '../../strings/tr'
import { daysAgo, item, MB, WINTEMP } from './fixtures'
import { ReviewPanel } from './ReviewPanel'
import type { Category, SuggestionItem } from './types'

function show(category: Category, items: SuggestionItem[], selected: string[] = []) {
  const props = { onToggle: vi.fn(), onClose: vi.fn(), onOpenInExplorer: vi.fn() }
  render(<ReviewPanel category={category} items={items} selected={new Set(selected)} {...props} />)
  return props
}

const row = (name: string) => screen.getByRole('listitem', { name })

test('review panel shows the Turkish reason line for each reason code', () => {
  const caches = [
    item({ name: 'Temp', category: 'Caches', reason: 'TempOld', lastUsedUtc: daysAgo(32) }),
    item({ name: 'Temp (tümü)', category: 'Caches', reason: 'TempOld', lastUsedUtc: null }),
    item({ name: 'npm', category: 'Caches', reason: 'NpmCache', lastUsedUtc: null }),
    item({ name: 'pip', category: 'Caches', reason: 'PipCache', lastUsedUtc: null }),
    item({ name: 'gradle-8.2', category: 'Caches', reason: 'GradleDistUnused', lastUsedUtc: daysAgo(120) }),
    item({ name: 'modules-2', category: 'Caches', reason: 'GradleCacheUnused', lastUsedUtc: daysAgo(95) }),
    item({ name: 'spring-core', category: 'Caches', reason: 'MavenUnused', lastUsedUtc: daysAgo(200) }),
    item({ name: 'Windows Temp', category: 'Caches', reason: 'WindowsTemp', lastUsedUtc: null }),
  ]
  show('Caches', caches)
  expect(within(row('Temp')).getByText('Geçici dosya · 32 gün önce')).toBeInTheDocument()
  expect(within(row('Temp (tümü)')).getByText(tr.reason.tempOldNoDate)).toBeInTheDocument()
  expect(within(row('npm')).getByText('Yeniden indirilebilir önbellek')).toBeInTheDocument()
  expect(within(row('pip')).getByText('Yeniden indirilebilir önbellek')).toBeInTheDocument()
  expect(within(row('gradle-8.2')).getByText('120 gündür kullanılmayan sürüm')).toBeInTheDocument()
  expect(within(row('modules-2')).getByText('95 gündür kullanılmayan sürüm')).toBeInTheDocument()
  expect(within(row('spring-core')).getByText('200 gündür kullanılmayan sürüm')).toBeInTheDocument()
  expect(within(row('Windows Temp')).getByText('Windows geçici dosyaları · 7 günden eski, kalıcı silinir')).toBeInTheDocument()
  expect(within(row('Windows Temp')).queryByText(/indirilebilir/)).not.toBeInTheDocument()
})

test('Windows Temp without elevation: admin tag, unknown size, restart hint; never ticked or counted', async () => {
  const user = userEvent.setup()
  const onElevate = vi.fn()
  const temp = item({ id: 't', name: 'Temp', category: 'Caches', reason: 'TempOld', sizeBytes: 200 * MB })
  render(
    <ReviewPanel
      category="Caches"
      items={[WINTEMP, temp]}
      selected={new Set(['w', 't'])}
      onToggle={vi.fn()}
      onClose={vi.fn()}
      onOpenInExplorer={vi.fn()}
      elevateBlocked={null}
      onElevate={onElevate}
    />,
  )
  const r = row('Windows Temp')
  expect(within(r).getByText(tr.review.admin)).toBeInTheDocument()
  expect(within(r).getByText(tr.review.sizeUnknown)).toBeInTheDocument()
  expect(within(r).queryByText('0 B')).not.toBeInTheDocument()
  expect(within(r).queryByText('999,0 MB')).not.toBeInTheDocument()
  const box = within(r).getByRole('checkbox', { name: 'Windows Temp' })
  expect(box).toBeDisabled()
  expect(box).not.toBeChecked()
  expect(within(r).getByText(tr.review.adminHint)).toBeInTheDocument()
  expect(screen.getByText(tr.review.selected(1, 200 * MB))).toBeInTheDocument()

  await user.click(within(r).getByRole('button', { name: tr.review.restartElevated }))
  expect(onElevate).toHaveBeenCalledTimes(1)
})

test('restart hint disabled with explanation when canElevate false', async () => {
  const user = userEvent.setup()
  const onElevate = vi.fn()
  render(
    <ReviewPanel
      category="Caches"
      items={[WINTEMP]}
      selected={new Set()}
      onToggle={vi.fn()}
      onClose={vi.fn()}
      onOpenInExplorer={vi.fn()}
      elevateBlocked={tr.shell.elevateUnavailable}
      onElevate={onElevate}
    />,
  )
  const btn = within(row('Windows Temp')).getByRole('button', { name: tr.review.restartElevated })
  expect(btn).toBeDisabled()
  expect(btn).toHaveAccessibleDescription(tr.shell.elevateUnavailable)
  await user.click(btn)
  expect(onElevate).not.toHaveBeenCalled()
})

test('without an elevate handler the admin hint still shows, with no button', () => {
  show('Caches', [WINTEMP])
  expect(within(row('Windows Temp')).getByText(tr.review.adminHint)).toBeInTheDocument()
  expect(screen.queryByRole('button', { name: tr.review.restartElevated })).not.toBeInTheDocument()
})

test('leftover and stale-file reason lines use months and years', () => {
  const { unmount } = render(
    <ReviewPanel
      category="Leftovers"
      items={[item({ name: 'Postman', lastUsedUtc: daysAgo(434) })]}
      selected={new Set()}
      onToggle={vi.fn()}
      onClose={vi.fn()}
      onOpenInExplorer={vi.fn()}
    />,
  )
  expect(screen.getByText('Postman artık kurulu değil · 14 aydır değişmedi')).toBeInTheDocument()
  unmount()

  show('StaleFiles', [
    item({ name: 'old.iso', category: 'StaleFiles', reason: 'StaleFile', lastUsedUtc: daysAgo(467) }),
    item({ name: 'setup.zip', category: 'StaleFiles', reason: 'StaleFile', lastUsedUtc: daysAgo(250) }),
    item({ name: 'vm.vhdx', category: 'StaleFiles', reason: 'StaleFile', lastUsedUtc: daysAgo(740) }),
  ])
  expect(within(row('old.iso')).getByText('En son 1 yıl 3 ay önce açıldı')).toBeInTheDocument()
  expect(within(row('setup.zip')).getByText('En son 8 ay önce açıldı')).toBeInTheDocument()
  expect(within(row('vm.vhdx')).getByText('En son 2 yıl önce açıldı')).toBeInTheDocument()
})

test('each row shows name with full path, size, last use and tags; Esc closes', async () => {
  const user = userEvent.setup()
  const props = show(
    'Leftovers',
    [
      item({ id: 'z', name: 'Zoom', sizeBytes: 30 * MB, confidence: 'Suspicious', lastUsedUtc: '2025-10-21T09:12:00.0000000Z' }),
      item({ id: 'd', name: 'Notes', category: 'StaleFiles', isPersonal: true, lastUsedUtc: null }),
    ],
    ['z'],
  )
  const dialog = screen.getByRole('dialog', { name: tr.suggestions.categories.Leftovers.title })
  expect(dialog).toHaveAttribute('aria-modal', 'true')
  const zoom = row('Zoom')
  expect(within(zoom).getByText('Zoom')).toHaveAttribute('title', 'C:\\Users\\u\\AppData\\Roaming\\Zoom')
  expect(within(zoom).getByText('30,0 MB')).toBeInTheDocument()
  expect(within(zoom).getByText(tr.review.lastUsed('21 Ekim 2025'))).toBeInTheDocument()
  expect(within(zoom).getByText(tr.review.suspicious)).toBeInTheDocument()
  expect(within(row('Notes')).getByText(tr.review.personal)).toBeInTheDocument()
  expect(within(row('Notes')).getByText(tr.review.lastUsedUnknown)).toBeInTheDocument()
  expect(screen.getByText(tr.review.selected(1, 30 * MB))).toBeInTheDocument()

  await user.click(within(zoom).getByRole('checkbox', { name: 'Zoom' }))
  expect(props.onToggle).toHaveBeenCalledWith('z')
  await user.keyboard('{Escape}')
  expect(props.onClose).toHaveBeenCalledTimes(1)
})

test('Tab and Shift+Tab stay inside the sheet', async () => {
  const user = userEvent.setup()
  show('Leftovers', [item({ name: 'Postman' })], [])
  const close = screen.getByRole('button', { name: tr.review.close })
  const done = screen.getByRole('button', { name: tr.review.done })
  expect(close).toHaveFocus()
  await user.tab({ shift: true })
  expect(done).toHaveFocus()
  await user.tab()
  expect(close).toHaveFocus()

  const sheet = screen.getByRole('dialog')
  expect(sheet).toHaveAttribute('tabindex', '-1')
  sheet.focus()
  await user.tab({ shift: true })
  expect(done).toHaveFocus()
})

test('an unknown-size item is never tickable or counted, even without the admin flag', () => {
  show('Caches', [item({ id: 'u', name: 'Unknown', category: 'Caches', sizeBytes: 500 * MB, sizeUnknown: true })], ['u'])
  const box = within(row('Unknown')).getByRole('checkbox', { name: 'Unknown' })
  expect(box).toBeDisabled()
  expect(box).not.toBeChecked()
  expect(within(row('Unknown')).getByText(tr.review.sizeUnknown)).toBeInTheDocument()
  expect(screen.getByText(tr.review.selected(0, 0))).toBeInTheDocument()
})
