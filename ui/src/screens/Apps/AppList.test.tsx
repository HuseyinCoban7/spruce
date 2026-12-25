import { render, screen, within } from '@testing-library/react'
import { expect, test, vi } from 'vitest'
import { tr } from '../../strings/tr'
import { AppList } from './AppList'
import { APPS } from './fixtures'

function rowOf(elevated: boolean) {
  const app = { ...APPS[0], blockedReason: 'NeedsAdmin' as const, canUninstall: false }
  render(<AppList apps={[app]} selectedId={null} months={6} now={new Date()} elevated={elevated} icons={{}} onSelect={vi.fn()} />)
  return screen.getByRole('listitem')
}

test('a program that needs admin rights shows a quiet shield, not a coloured tag', () => {
  const row = rowOf(false)
  expect(within(row).getByTitle(tr.apps.tagAdmin)).toHaveClass('ap-shield')
  expect(within(row).getByText(tr.apps.tagAdmin)).toHaveClass('visually-hidden')
  expect(row.querySelector('.ap-tag.info')).toBeNull()
})

test('the elevated copy shows no shield', () => {
  expect(within(rowOf(true)).queryByTitle(tr.apps.tagAdmin)).toBeNull()
})

test('the protection reason is shown in Turkish, never as the host\'s enum name', () => {
  expect(tr.apps.protectedReason('EnvironmentVariable')).toBe('Korunan program: Ortam değişkeni (PATH vb.)')
})
