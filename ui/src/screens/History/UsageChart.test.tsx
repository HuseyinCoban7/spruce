import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test } from 'vitest'
import { formatBytes } from '../../format'
import { tr } from '../../strings/tr'
import { GROWN_VIEW } from './fixtures'
import { UsageChart } from './UsageChart'

const THRESHOLD = GROWN_VIEW.lowSpaceThresholdBytes

test('draws one circle per point and a dashed threshold line', () => {
  const { container } = render(<UsageChart points={GROWN_VIEW.points} thresholdBytes={THRESHOLD} />)
  expect(container.querySelectorAll('circle')).toHaveLength(3)
  const line = container.querySelector('line.chart-threshold')
  expect(line).not.toBeNull()
  expect(line).toHaveAttribute('stroke-dasharray')
  expect(line).toHaveAttribute('stroke', 'var(--danger)')
  expect(screen.getByText(tr.history.thresholdLine)).toBeInTheDocument()
  expect(container.innerHTML).not.toMatch(/NaN/)
})

test('points have accessible labels with date, size and kind', () => {
  render(<UsageChart points={GROWN_VIEW.points} thresholdBytes={THRESHOLD} />)
  const label = tr.history.pointLabel('1 Ekim 2026', 420 * 1024 ** 3, 'Scheduled')
  expect(screen.getByRole('img', { name: label })).toBeInTheDocument()
  expect(label).toContain(formatBytes(420 * 1024 ** 3))
  expect(label).toContain(tr.history.kind.Scheduled)
})

test('the chart is one tab stop on the newest point; arrows, Home and End move between points', async () => {
  const user = userEvent.setup()
  const { container } = render(<UsageChart points={GROWN_VIEW.points} thresholdBytes={THRESHOLD} />)
  const dots = [...container.querySelectorAll('circle')]
  expect(container.querySelector('.chart-tip')).toBeNull()

  await user.tab()
  expect(dots[2]).toHaveFocus()
  expect(container.querySelector('.chart-tip')).not.toBeNull()
  await user.keyboard('{ArrowRight}') // already at the end
  expect(dots[2]).toHaveFocus()
  await user.keyboard('{ArrowLeft}')
  expect(dots[1]).toHaveFocus()
  await user.keyboard('{Home}')
  expect(dots[0]).toHaveFocus()
  await user.keyboard('{End}')
  expect(dots[2]).toHaveFocus()

  await user.tab()
  expect(document.body).toHaveFocus()
  expect(container.querySelector('.chart-tip')).toBeNull()
})

test('single point renders without NaN', () => {
  const { container } = render(<UsageChart points={[GROWN_VIEW.points[0]]} thresholdBytes={THRESHOLD} />)
  expect(container.querySelectorAll('circle')).toHaveLength(1)
  expect(container.innerHTML).not.toMatch(/NaN/)
})

test('the value axis starts at zero and names round sizes up to the disk size', () => {
  const { container } = render(<UsageChart points={GROWN_VIEW.points} thresholdBytes={THRESHOLD} />)
  const ticks = [...container.querySelectorAll('.chart-tick')]
  expect(ticks.map((t) => t.textContent)).toEqual(['0', '200 GB', '400 GB'])
  // 400 of 500 GB used sits on the 400 GB grid line, well above the baseline.
  const dot = container.querySelector('circle')!
  const grid = [...container.querySelectorAll('.chart-grid')].at(-1)!
  expect(Number(dot.getAttribute('cy'))).toBeCloseTo(Number(grid.getAttribute('y1')))
})
