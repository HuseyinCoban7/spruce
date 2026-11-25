import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test, vi } from 'vitest'
import { formatBytes } from '../../format'
import { tr } from '../../strings/tr'
import { item, ROOT_LISTING } from './fixtures'
import { TopBars } from './TopBars'
import type { ChildItem, Rest } from './types'

function renderBars(items: ChildItem[], rest: Rest | null = null, parentBytes = 1600) {
  const handlers = { onOpen: vi.fn(), onExplorer: vi.fn(), onProtect: vi.fn() }
  render(<TopBars items={items} rest={rest} parentBytes={parentBytes} {...handlers} />)
  return handlers
}

const rows = () => within(screen.getByRole('list', { name: tr.diskMap.barsHeading })).getAllByRole('listitem')

test('top bars show at most 10 items plus a Diğer bar with rest totals', () => {
  // 15 items of 1500, 1400 … 100 bytes; items 11–15 (500 … 100) go into "Diğer" with rest.
  const items = Array.from({ length: 15 }, (_, i) => item(`d${i + 1}`, 'C:\\', (15 - i) * 100))
  renderBars(items, { count: 185, sizeBytes: 5000 }, 20000)

  const all = rows()
  expect(all).toHaveLength(11)
  expect(all[0]).toHaveTextContent('d1')
  expect(all[9]).toHaveTextContent('d10')
  const other = all[10]
  expect(other).toHaveTextContent(tr.diskMap.others(190))
  expect(other).toHaveTextContent(formatBytes(500 + 400 + 300 + 200 + 100 + 5000))
  expect(within(other).queryByRole('button')).toBeNull()
})

test('no Diğer bar when everything fits in ten', () => {
  renderBars(ROOT_LISTING.items)
  expect(rows()).toHaveLength(4)
  expect(screen.queryByText(/^Diğer/)).toBeNull()
})

test('clicking a folder bar opens it; file bars are not clickable', async () => {
  const user = userEvent.setup()
  const h = renderBars(ROOT_LISTING.items)

  await user.click(screen.getByRole('button', { name: 'Users' }))
  expect(h.onOpen).toHaveBeenCalledWith(ROOT_LISTING.items[2])

  // keyboard: folder bars are real buttons
  screen.getByRole('button', { name: 'Windows' }).focus()
  await user.keyboard('{Enter}')
  expect(h.onOpen).toHaveBeenCalledWith(ROOT_LISTING.items[1])

  expect(screen.queryByRole('button', { name: 'big.iso' })).toBeNull()
  await user.click(screen.getByText('big.iso'))
  expect(h.onOpen).toHaveBeenCalledTimes(2)
})

test('each row shows size, share of parent and an Explorer button', async () => {
  const user = userEvent.setup()
  const h = renderBars(ROOT_LISTING.items)

  const iso = rows()[0]
  expect(iso).toHaveTextContent(formatBytes(700))
  expect(iso).toHaveTextContent('%43,8')
  await user.click(within(iso).getByRole('button', { name: tr.actions.forItem(tr.actions.explorer, 'big.iso') }))
  expect(h.onExplorer).toHaveBeenCalledWith(ROOT_LISTING.items[0])
  // files never get the add-protection button
  expect(within(iso).queryByRole('button', { name: new RegExp(tr.actions.protect) })).toBeNull()

  await user.click(screen.getByRole('button', { name: tr.actions.forItem(tr.actions.protect, 'Users') }))
  expect(h.onProtect).toHaveBeenCalledWith(ROOT_LISTING.items[2])
})

test('protected item shows lock and reason, has no add-protection button', () => {
  renderBars(ROOT_LISTING.items)
  const [, windows, , tools] = rows()

  expect(within(windows).getByText(tr.protection.System)).toBeInTheDocument()
  expect(within(windows).getByText(tr.item.lock)).toBeInTheDocument()
  expect(within(windows).queryByRole('button', { name: new RegExp(tr.actions.protect) })).toBeNull()
  expect(within(windows).getByRole('button', { name: tr.actions.forItem(tr.actions.explorer, 'Windows') })).toBeInTheDocument()

  expect(within(tools).getByText(tr.item.protectedContains(tr.protection.DevTool))).toBeInTheDocument()
  expect(within(tools).queryByRole('button', { name: new RegExp(tr.actions.protect) })).toBeNull()
})

test('exact-only System folder shows the muted folder-only note and keeps the protect button', async () => {
  const user = userEvent.setup()
  const docs = item('Documents', 'C:\\Users\\u', 500, { protection: { reason: 'System', contains: false, exact: true } })
  const win = item('Windows', 'C:\\', 400,{ protection: { reason: 'System', contains: false, exact: false } })
  const h = renderBars([docs, win])
  const [docsRow, winRow] = rows()

  const note = within(docsRow).getByText(tr.protection.exactSystem)
  expect(note).toHaveClass('muted')
  expect(within(docsRow).queryByText(tr.protection.System)).toBeNull()
  expect(within(docsRow).queryByText(tr.item.lock)).toBeNull()
  expect(docsRow).not.toHaveClass('locked')
  await user.click(within(docsRow).getByRole('button', { name: tr.actions.forItem(tr.actions.protect, 'Documents') }))
  expect(h.onProtect).toHaveBeenCalledWith(docs)

  expect(within(winRow).getByText(tr.protection.System)).toBeInTheDocument()
  expect(within(winRow).getByText(tr.item.lock)).toBeInTheDocument()
  expect(winRow).toHaveClass('locked')
  expect(within(winRow).queryByRole('button', { name: new RegExp(tr.actions.protect) })).toBeNull()
})

test('long names are truncated with full name in title', () => {
  const long = 'Çok uzun bir klasör adı ' + 'x'.repeat(200)
  const file = 'çok-uzun-dosya-' + 'y'.repeat(200) + '.bin'
  renderBars([item(long, 'C:\\', 900), item(file, 'C:\\', 800, { isDirectory: false })])

  const dirName = screen.getByText(long)
  expect(dirName).toHaveClass('tb-name')
  expect(dirName.closest('[title]')).toHaveAttribute('title', long)
  const fileName = screen.getByText(file)
  expect(fileName).toHaveClass('tb-name')
  expect(fileName.closest('[title]')).toHaveAttribute('title', file)
})

test('bars never get NaN widths, even when every item is empty', () => {
  const { container } = render(
    <TopBars items={[item('a', 'C:\\', 0), item('b', 'C:\\', 0)]} rest={null} parentBytes={0} onOpen={vi.fn()} onExplorer={vi.fn()} onProtect={vi.fn()} />,
  )
  expect(container.innerHTML).not.toMatch(/NaN/)
})
