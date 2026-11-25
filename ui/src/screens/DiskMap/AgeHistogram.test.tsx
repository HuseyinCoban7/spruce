import { render, screen, within } from '@testing-library/react'
import { expect, test } from 'vitest'
import { tr } from '../../strings/tr'
import { AgeHistogram } from './AgeHistogram'

const GB = 1024 ** 3

test('age histogram bar heights are proportional and labelled', () => {
  const { container } = render(<AgeHistogram ages={[GB, 0, 2 * GB, 0, 4 * GB]} />)

  const chart = screen.getByRole('list', { name: tr.diskMap.agesHeading })
  const buckets = within(chart).getAllByRole('listitem')
  expect(buckets).toHaveLength(5)
  tr.diskMap.ages.forEach((label, i) => expect(buckets[i]).toHaveTextContent(label))

  const bars = container.querySelectorAll<HTMLElement>('.age-bar')
  expect(bars[0].style.height).toBe('25%')
  expect(bars[2].style.height).toBe('50%')
  expect(bars[4].style.height).toBe('100%')
  expect(bars[1]).toHaveClass('zero')
  expect(bars[3]).toHaveClass('zero')

  expect(within(buckets[0]).getByText('1,0 GB')).toBeInTheDocument()
  expect(within(buckets[2]).getByText('2,0 GB')).toBeInTheDocument()
  expect(within(buckets[4]).getByText('4,0 GB')).toBeInTheDocument()
  expect(within(buckets[1]).getByText('0 B')).toBeInTheDocument()
})

test('age histogram with no data keeps every bar at the baseline without NaN', () => {
  const { container } = render(<AgeHistogram ages={[0, 0, 0, 0, 0]} />)

  const bars = container.querySelectorAll('.age-bar')
  expect(bars).toHaveLength(5)
  bars.forEach((b) => expect(b).toHaveClass('zero'))
  expect(container.innerHTML).not.toMatch(/NaN/)
})
