import { render, screen } from '@testing-library/react'
import { expect, test } from 'vitest'
import { tr } from '../strings/tr'
import { Card } from './Card'
import { ElevateButton } from './ElevateButton'
import { elevateBlockedText } from './elevateBlocked'
import { EmptyState } from './EmptyState'
import { PageHeader } from './PageHeader'
import { Skeleton } from './Skeleton'

test('PageHeader renders title, subtitle and actions', () => {
  const { container } = render(<PageHeader title="Geçmiş" subtitle="Son işlemler" actions={<button type="button">Yenile</button>} />)
  expect(screen.getByRole('heading', { level: 1, name: 'Geçmiş' })).toBeInTheDocument()
  expect(screen.getByText('Son işlemler')).toHaveClass('page-sub')
  expect(screen.getByRole('button', { name: 'Yenile' }).parentElement).toHaveClass('page-actions')
  expect(container.querySelector('header.page-header')).not.toBeNull()
})

test('Card renders heading when title given', () => {
  const { rerender, container } = render(
    <Card title="Özet" actions={<button type="button">Eylem</button>} className="extra" aria-label="özet kartı">
      içerik
    </Card>,
  )
  expect(screen.getByRole('heading', { level: 2, name: 'Özet' })).toBeInTheDocument()
  expect(screen.getByRole('button', { name: 'Eylem' })).toBeInTheDocument()
  expect(screen.getByRole('region', { name: 'özet kartı' })).toHaveClass('card', 'extra')
  rerender(<Card>içerik</Card>)
  expect(screen.queryByRole('heading')).not.toBeInTheDocument()
  expect(container.querySelector('section.card')).not.toBeNull()
})

test('EmptyState has status role and texts', () => {
  render(<EmptyState icon={<span data-testid="ic" />} title="Boş" text="Burada bir şey yok" action={<button type="button">Tara</button>} />)
  const box = screen.getByRole('status')
  expect(box).toHaveClass('empty-state')
  expect(box).toHaveTextContent('Boş')
  expect(box).toHaveTextContent('Burada bir şey yok')
  expect(screen.getByTestId('ic')).toBeInTheDocument()
  expect(screen.getByRole('button', { name: 'Tara' })).toBeInTheDocument()
  expect(box).not.toHaveClass('error')
})

test('EmptyState with error tone is an alert with a warning icon', () => {
  render(<EmptyState tone="error" title="Yüklenemedi" text="Bir hata oldu" />)
  const box = screen.getByRole('alert')
  expect(box).toHaveClass('empty-state', 'error')
  expect(box).toHaveTextContent('Yüklenemedi')
  expect(box).toHaveTextContent('Bir hata oldu')
  expect(box.querySelector('.empty-icon svg')).not.toBeNull()
  expect(screen.queryByRole('status')).toBeNull()
})

test('Skeleton renders N rows and an accessible loading text', () => {
  const { container } = render(<Skeleton rows={4} height={20} />)
  const rows = container.querySelectorAll('.skeleton-row')
  expect(rows).toHaveLength(4)
  expect((rows[0] as HTMLElement).style.height).toBe('20px')
  expect(container.querySelector('.skeleton > [aria-hidden="true"]')).not.toBeNull()
  expect(screen.getByText(tr.common.loading)).toHaveClass('visually-hidden')
})

const BASE = { isElevated: false, canElevate: true, volume: 'C:\\', freeBytes: 1, totalBytes: 2 }

test('elevateBlockedText: unknown info works, each reason has its text (R34)', () => {
  expect(elevateBlockedText(null)).toBeNull()
  expect(elevateBlockedText({ ...BASE, elevateBlocked: null })).toBeNull()
  expect(elevateBlockedText({ ...BASE, elevateBlocked: 'notInstalled', canElevate: false })).toBe(tr.shell.elevateUnavailable)
  // An older reply without the field: canElevate false still means not installed.
  expect(elevateBlockedText({ ...BASE, canElevate: false })).toBe(tr.shell.elevateUnavailable)
  expect(elevateBlockedText({ ...BASE, elevateBlocked: 'unsafeEnvironment', elevateBlockedVariable: 'COREHOST_TRACE' })).toBe(
    'Güvenlik nedeniyle yönetici modu açılamaz: ortamda COREHOST_TRACE tanımlı.',
  )
  expect(elevateBlockedText({ ...BASE, elevateBlocked: 'unsafeEnvironment', elevateBlockedVariable: null })).toBe(
    tr.shell.elevateUnsafeUnknown,
  )
  expect(tr.shell.elevateUnavailable).toBe('Yönetici modu yalnızca kurulu sürümde kullanılabilir.')
})

test('ElevateButton: blocked shows the reason and does nothing; null works', async () => {
  const calls: number[] = []
  const { rerender } = render(<ElevateButton blocked="Neden" onElevate={() => calls.push(1)} title="İpucu">Yükselt</ElevateButton>)
  const btn = screen.getByRole('button', { name: 'Yükselt' })
  expect(btn).toBeDisabled()
  expect(btn).toHaveAccessibleDescription('Neden')
  expect(btn).toHaveAttribute('title', 'Neden')
  rerender(<ElevateButton blocked={null} onElevate={() => calls.push(1)} title="İpucu">Yükselt</ElevateButton>)
  expect(btn).toBeEnabled()
  expect(btn).toHaveAttribute('title', 'İpucu')
  expect(screen.queryByText('Neden')).not.toBeInTheDocument()
  btn.click()
  expect(calls).toEqual([1])
})
