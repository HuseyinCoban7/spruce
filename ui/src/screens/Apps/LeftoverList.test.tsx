import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, test, vi } from 'vitest'
import { tr } from '../../strings/tr'
import { leftover } from './fixtures'
import { LeftoverList } from './LeftoverList'

describe('LeftoverList notes', () => {
  test('an unreadable program inventory has its own note, not a program name', () => {
    const row = leftover('f1', 'Discord', { label: 'Suspicious', defaultSelected: false, note: 'inventory_unavailable' })

    render(<LeftoverList items={[row]} selected={new Set()} elevated={false} onToggle={vi.fn()} />)

    expect(screen.getByText(tr.uninstall.notes.inventory_unavailable)).toBeInTheDocument()
    expect(screen.queryByText(tr.uninstall.notes.suspicious('inventory_unavailable'))).not.toBeInTheDocument()
  })
})

test('clicking the name ticks the row', async () => {
  const onToggle = vi.fn()
  render(<LeftoverList items={[leftover('f1', 'Discord')]} selected={new Set()} elevated onToggle={onToggle} />)

  await userEvent.setup().click(screen.getByText('Discord'))

  expect(onToggle).toHaveBeenCalledExactlyOnceWith('f1')
})
