import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test, vi } from 'vitest'
import { tr } from '../strings/tr'
import { Sidebar } from './Sidebar'

const GB = 1024 ** 3
const INFO = { isElevated: true, canElevate: true, volume: 'C:\\', freeBytes: 241.3 * GB, totalBytes: 952.5 * GB }

test('sidebar marks the current screen and navigates', async () => {
  const user = userEvent.setup()
  const onNavigate = vi.fn()
  render(<Sidebar screen="suggestions" onNavigate={onNavigate} info={INFO} onElevate={() => {}} />)

  const nav = screen.getByRole('navigation', { name: tr.nav.label })
  const current = within(nav).getByRole('button', { name: tr.nav.suggestions })
  expect(current).toHaveAttribute('aria-current', 'page')
  expect(within(nav).getByRole('button', { name: tr.nav.diskMap })).not.toHaveAttribute('aria-current')

  await user.click(within(nav).getByRole('button', { name: tr.nav.diskMap }))
  expect(onNavigate).toHaveBeenCalledWith('diskmap')
  await user.click(within(nav).getByRole('button', { name: tr.nav.settings }))
  expect(onNavigate).toHaveBeenCalledWith('settings')

  // Brand and drive usage ("C: 711,2 GB / 952,5 GB") with a bar.
  expect(screen.getByText(tr.app.title)).toBeInTheDocument()
  expect(screen.getByText('C: 711,2 GB / 952,5 GB')).toBeInTheDocument()
  const bar = screen.getByRole('progressbar', { name: tr.shell.usageLabel })
  expect(bar).toHaveAttribute('aria-valuenow', String(Math.round((711.2 / 952.5) * 100)))
})

test('sidebar shows elevate button only when not elevated', async () => {
  const user = userEvent.setup()
  const onElevate = vi.fn()
  const { rerender } = render(<Sidebar screen="diskmap" onNavigate={() => {}} info={INFO} onElevate={onElevate} />)
  expect(screen.queryByRole('button', { name: tr.shell.elevate })).not.toBeInTheDocument()

  rerender(<Sidebar screen="diskmap" onNavigate={() => {}} info={{ ...INFO, isElevated: false }} onElevate={onElevate} />)
  const btn = screen.getByRole('button', { name: tr.shell.elevate })
  expect(btn).toHaveAttribute('title', tr.shell.elevateHint)
  await user.click(btn)
  expect(onElevate).toHaveBeenCalledOnce()

  // No info yet: no usage, no elevate button.
  rerender(<Sidebar screen="diskmap" onNavigate={() => {}} info={null} onElevate={onElevate} />)
  expect(screen.queryByRole('button', { name: tr.shell.elevate })).not.toBeInTheDocument()
  expect(screen.queryByRole('progressbar')).not.toBeInTheDocument()
})

test('elevate button disabled with explanation when canElevate false', async () => {
  // F1: the development build (or any copy outside Program Files) is never relaunched elevated.
  const user = userEvent.setup()
  const onElevate = vi.fn()
  render(
    <Sidebar screen="diskmap" onNavigate={() => {}} info={{ ...INFO, isElevated: false, canElevate: false }} onElevate={onElevate} />,
  )
  const btn = screen.getByRole('button', { name: tr.shell.elevate })
  expect(btn).toBeDisabled()
  expect(btn).toHaveAccessibleDescription(tr.shell.elevateUnavailable)
  expect(btn).toHaveAttribute('title', tr.shell.elevateUnavailable)
  expect(screen.getByText(tr.shell.elevateUnavailable)).toBeInTheDocument()
  await user.click(btn)
  expect(onElevate).not.toHaveBeenCalled()
  expect(tr.shell.elevateUnavailable).toBe('Yönetici modu yalnızca kurulu sürümde kullanılabilir.')
})

test('sidebar lists Geçmiş between Uygulamalar and Ayarlar', async () => {
  const user = userEvent.setup()
  const onNavigate = vi.fn()
  render(<Sidebar screen="suggestions" onNavigate={onNavigate} info={INFO} onElevate={() => {}} />)
  const nav = screen.getByRole('navigation', { name: tr.nav.label })
  expect(within(nav).getAllByRole('button').map((b) => b.textContent)).toEqual([
    tr.nav.suggestions,
    tr.nav.diskMap,
    tr.nav.apps,
    tr.nav.history,
    tr.nav.settings,
  ])
  await user.click(within(nav).getByRole('button', { name: tr.nav.apps }))
  expect(onNavigate).toHaveBeenCalledWith('apps')
  await user.click(within(nav).getByRole('button', { name: tr.nav.history }))
  expect(onNavigate).toHaveBeenCalledWith('history')
})

test('Sidebar history item has an icon box', () => {
  render(<Sidebar screen="suggestions" onNavigate={() => {}} info={INFO} onElevate={() => {}} />)
  const item = screen.getByRole('button', { name: tr.nav.history })
  expect(item).toHaveClass('nav-history')
  expect(item.querySelector('.nav-icon svg')).not.toBeNull()
})
