import { arc, pie, type PieArcDatum } from 'd3-shape'
import type { JSX } from 'react'
import { formatBytes, formatPercent } from '../../format'
import { tr } from '../../strings/tr'

interface Slice {
  index: number
  bytes: number
}

const SIZE = 184
const OUTER = SIZE / 2 - 4
const INNER = OUTER - 18

const PAD = 0.018
const shape = arc<PieArcDatum<Slice>>().innerRadius(INNER).outerRadius(OUTER).cornerRadius(3)

const color = (index: number) => `var(--cat-${index}, var(--cat-8))`

/** File-type ring: one arc per non-empty category, folder total in the middle, legend with shares below. */
export function CategoryDonut({ categories, total }: { categories: number[]; total: number }): JSX.Element {
  const slices: Slice[] = categories
    .map((bytes, index) => ({ index, bytes: Number.isFinite(bytes) && bytes > 0 ? bytes : 0 }))
    .filter((s) => s.bytes > 0)
  const sum = slices.reduce((a, s) => a + s.bytes, 0)

  if (sum <= 0) return <p className="chart-empty">{tr.diskMap.emptyFolder}</p>

  // A lone category needs no gap: padding would leave a notch in the full ring.
  const arcs = pie<Slice>()
    .value((s) => s.bytes)
    .sort(null)
    .padAngle(slices.length === 1 ? 0 : PAD)(slices)
  const legend = [...slices].sort((a, b) => b.bytes - a.bytes)

  return (
    <div className="donut">
      <svg
        className="donut-svg"
        viewBox={`0 0 ${SIZE} ${SIZE}`}
        width={SIZE}
        height={SIZE}
        role="img"
        aria-label={tr.diskMap.donutLabel(total)}
      >
        <g transform={`translate(${SIZE / 2} ${SIZE / 2})`}>
          <circle className="donut-track" r={(INNER + OUTER) / 2} strokeWidth={OUTER - INNER} />
          {arcs.map((a) => (
            <path key={a.data.index} className="arc" d={shape(a) ?? undefined} style={{ fill: color(a.data.index) }}>
              <title>{`${categoryName(a.data.index)}: ${formatBytes(a.data.bytes)}`}</title>
            </path>
          ))}
          <text className="donut-total" textAnchor="middle" y={2}>
            {formatBytes(total)}
          </text>
          <text className="donut-caption" textAnchor="middle" y={20}>
            {tr.diskMap.total}
          </text>
        </g>
      </svg>
      <ul className="legend" aria-label={tr.diskMap.typesHeading}>
        {legend.map((s) => (
          <li key={s.index} title={formatBytes(s.bytes)}>
            <span className="swatch" style={{ background: color(s.index) }} aria-hidden="true" />
            <span className="legend-name">{categoryName(s.index)}</span>
            <span className="legend-pct">{formatPercent(s.bytes, sum)}</span>
          </li>
        ))}
      </ul>
    </div>
  )
}

function categoryName(index: number): string {
  const names = tr.diskMap.categories
  return names[index] ?? names[names.length - 1]
}
