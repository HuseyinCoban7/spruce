import { render, screen, within } from '@testing-library/react'
import { expect, test } from 'vitest'
import { formatBytes } from '../../format'
import { tr } from '../../strings/tr'
import { CategoryDonut } from './CategoryDonut'

test('donut renders one arc per non-zero category and the total label', () => {
  const { container } = render(<CategoryDonut categories={[400, 0, 0, 300, 0, 0, 0, 300, 0]} total={1000} />)

  expect(container.querySelectorAll('path.arc')).toHaveLength(3)
  expect(screen.getByText(formatBytes(1000))).toBeInTheDocument()
  expect(screen.getByRole('img', { name: tr.diskMap.donutLabel(1000) })).toBeInTheDocument()

  const legend = screen.getByRole('list', { name: tr.diskMap.typesHeading })
  const rows = within(legend).getAllByRole('listitem')
  expect(rows).toHaveLength(3)
  expect(rows[0]).toHaveTextContent(tr.diskMap.categories[0])
  expect(rows[0]).toHaveTextContent('%40,0')
  expect(within(legend).getByText(tr.diskMap.categories[3])).toBeInTheDocument()
  expect(within(legend).getByText(tr.diskMap.categories[7])).toBeInTheDocument()
  expect(within(legend).queryByText(tr.diskMap.categories[1])).toBeNull()
  expect(container.innerHTML).not.toMatch(/NaN/)
})

test('donut with all-zero categories renders empty state without NaN', () => {
  const { container } = render(<CategoryDonut categories={[0, 0, 0, 0, 0, 0, 0, 0, 0]} total={0} />)

  expect(container.querySelectorAll('path.arc')).toHaveLength(0)
  expect(screen.getByText(tr.diskMap.emptyFolder)).toBeInTheDocument()
  expect(container.innerHTML).not.toMatch(/NaN/)
})

test('donut with a single category draws a full ring without NaN', () => {
  const { container } = render(<CategoryDonut categories={[0, 0, 0, 0, 0, 0, 0, 0, 512]} total={512} />)

  expect(container.querySelectorAll('path.arc')).toHaveLength(1)
  expect(screen.getByRole('listitem')).toHaveTextContent('%100,0')
  expect(container.innerHTML).not.toMatch(/NaN/)
})
