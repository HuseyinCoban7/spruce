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

test('point has accessible label with date, size and kind', async () => {
  const user = userEvent.setup()
  const { container } = render(<UsageChart points={GROWN_VIEW.points} thresholdBytes={THRESHOLD} />)
  const label = tr.history.pointLabel('1 Ekim 2026', 420 * 1024 ** 3, 'Scheduled')
  const dot = screen.getByLabelText(label)
  expect(dot).toHaveAttribute('tabindex', '0')
  expect(label).toContain(formatBytes(420 * 1024 ** 3))
  expect(label).toContain(tr.history.kind.Scheduled)
  // Focus shows the tooltip; leaving hides it.
  expect(container.querySelector('.chart-tip')).toBeNull()
  await user.tab()
  expect(container.querySelector('.chart-tip')).not.toBeNull()
  await user.tab()
  await user.tab()
  await user.tab()
  expect(container.querySelector('.chart-tip')).toBeNull()
})

test('single point renders without NaN', () => {
  const { container } = render(<UsageChart points={[GROWN_VIEW.points[0]]} thresholdBytes={THRESHOLD} />)
  expect(container.querySelectorAll('circle')).toHaveLength(1)
  expect(container.innerHTML).not.toMatch(/NaN/)
})
