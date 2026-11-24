import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test, vi } from 'vitest'
import { tr } from '../../strings/tr'
import { ROOT_LISTING } from './fixtures'
import ItemList from './ItemList'

function setup() {
  const handlers = { onOpen: vi.fn(), onExplorer: vi.fn(), onRecycle: vi.fn(), onProtect: vi.fn() }
  render(<ItemList items={ROOT_LISTING.items} parentBytes={ROOT_LISTING.sizeBytes} {...handlers} />)
  return handlers
}

test('protected item has no recycle button and shows lock', () => {
  setup()
  const row = screen.getByRole('listitem', { name: 'Windows' })
  expect(within(row).queryByRole('button', { name: /Geri Dönüşüm/ })).toBeNull()
  expect(within(row).getByText(/🔒/)).toBeInTheDocument()
  expect(within(row).getByText(tr.protection.System)).toBeInTheDocument()
})

test('folder containing protected items is treated as protected and says so', () => {
  setup()
  const row = screen.getByRole('listitem', { name: 'Users' })
  expect(within(row).queryByRole('button', { name: /Geri Dönüşüm/ })).toBeNull()
  expect(within(row).getByText(tr.item.protectedContains(tr.protection.DevTool))).toBeInTheDocument()
})

test('unprotected row shows size and percentage of parent and fires actions', async () => {
  const h = setup()
  const row = screen.getByRole('listitem', { name: 'big.iso' })
  expect(within(row).getByText('800 B')).toBeInTheDocument()
  expect(within(row).getByText('%50,0')).toBeInTheDocument()
  await userEvent.click(within(row).getByRole('button', { name: new RegExp(tr.actions.recycle) }))
  expect(h.onRecycle).toHaveBeenCalledWith(ROOT_LISTING.items[0])
  await userEvent.click(within(row).getByRole('button', { name: new RegExp(tr.actions.explorer) }))
  expect(h.onExplorer).toHaveBeenCalledWith(ROOT_LISTING.items[0])
  await userEvent.click(within(row).getByRole('button', { name: new RegExp(tr.actions.protect) }))
  expect(h.onProtect).toHaveBeenCalledWith(ROOT_LISTING.items[0])
})

test('clicking a folder name opens it, files are not clickable', async () => {
  const h = setup()
  await userEvent.click(screen.getByRole('button', { name: 'Windows' }))
  expect(h.onOpen).toHaveBeenCalledWith(ROOT_LISTING.items[1])
  expect(screen.queryByRole('button', { name: 'big.iso' })).toBeNull()
})
