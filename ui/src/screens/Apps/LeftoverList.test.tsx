import { render, screen } from '@testing-library/react'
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
