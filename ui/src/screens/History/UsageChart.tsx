import { area, line } from 'd3-shape'
import { useLayoutEffect, useRef, useState, type JSX, type KeyboardEvent } from 'react'
import { formatBytes, longDate } from '../../format'
import { tr } from '../../strings/tr'
import type { HistoryView } from './types'

const DEFAULT_W = 640
const H = 240
const PAD = { left: 60, right: 12, top: 14, bottom: 28 }
const PLOT_H = H - PAD.top - PAD.bottom
const GB = 1024 ** 3
const STEPS_GB = [1, 2, 5].flatMap((n) => [1, 10, 100, 1000, 10000].map((m) => n * m)).sort((a, b) => a - b)

/** Round sizes from zero up to `max` bytes, at most five of them. */
function ticksTo(max: number): number[] {
  const gb = max / GB
  const step = STEPS_GB.find((s) => gb / s < 5) ?? gb
  return Array.from({ length: Math.floor(gb / step) + 1 }, (_, i) => i * step * GB)
}

const tickLabel = (bytes: number) => (bytes === 0 ? '0' : `${Math.round(bytes / GB).toLocaleString('tr-TR')} GB`)

type Point = HistoryView['points'][number]

/**
 * Used-space line over time with the low-space threshold, on a scale from zero to the disk size: the filled area is the
 * share of the disk in use. Drawn at its real pixel width, so the texts keep their size. The points are one tab stop:
 * arrows, Home and End move.
 */
export function UsageChart({ points, thresholdBytes }: { points: Point[]; thresholdBytes: number }): JSX.Element {
  const [active, setActive] = useState<number | null>(null)
  // The point Tab lands on: the last one focused, at first the newest.
  const [stop, setStop] = useState<number | null>(null)
  const dots = useRef<Array<SVGCircleElement | null>>([])
  const svg = useRef<SVGSVGElement>(null)
  const [W, setW] = useState(DEFAULT_W)
  useLayoutEffect(() => {
    const el = svg.current
    if (!el || typeof ResizeObserver === 'undefined') return
    const observer = new ResizeObserver(([entry]) => {
      const width = Math.round(entry.contentRect.width)
      if (width > 0) setW(width)
    })
    observer.observe(el)
    return () => observer.disconnect()
  }, [])
  const PLOT_W = W - PAD.left - PAD.right
  const end = points.length - 1
  const tabStop = Math.min(stop ?? end, end)

  function onKeyDown(e: KeyboardEvent, i: number) {
    const target = { ArrowLeft: i - 1, ArrowRight: i + 1, Home: 0, End: end }[e.key]
    if (target === undefined) return
    e.preventDefault()
    dots.current[Math.min(end, Math.max(0, target))]?.focus()
  }

  const times = points.map((p) => new Date(p.takenUtc).getTime())
  const used = points.map((p) => p.usedBytes)
  const last = points[points.length - 1]
  const thresholdValue = last.totalBytes - thresholdBytes

  const t0 = Math.min(...times)
  const t1 = Math.max(...times)
  const top = Math.max(1, ...points.map((p) => p.totalBytes), ...used)

  // A single scan (or several at one instant) sits in the middle.
  const x = (t: number) => (t1 > t0 ? PAD.left + ((t - t0) / (t1 - t0)) * PLOT_W : PAD.left + PLOT_W / 2)
  const y = (v: number) => PAD.top + PLOT_H - (v / top) * PLOT_H
  const bottom = PAD.top + PLOT_H
  const thresholdY = Math.min(bottom, Math.max(PAD.top, y(thresholdValue)))

  const coords = points.map((p, i) => ({ x: x(times[i]), y: y(p.usedBytes) }))
  const linePath = line<{ x: number; y: number }>().x((c) => c.x).y((c) => c.y)(coords)
  const areaPath = area<{ x: number; y: number }>().x((c) => c.x).y0(bottom).y1((c) => c.y)(coords)

  const tip = active === null ? null : { c: coords[active], p: points[active] }
  const tipText = tip ? `${longDate(tip.p.takenUtc)} · ${formatBytes(tip.p.usedBytes)}` : ''
  const tipW = tipText.length * 6.8 + 16
  const tipX = tip ? Math.min(W - PAD.right - tipW, Math.max(PAD.left, tip.c.x - tipW / 2)) : 0
  const tipY = tip ? (tip.c.y > PAD.top + 34 ? tip.c.y - 34 : tip.c.y + 12) : 0

  return (
    <svg ref={svg} className="usage-chart" height={H} viewBox={`0 0 ${W} ${H}`} role="group" aria-label={tr.history.chartTitle}>
      {ticksTo(top).map((v) => (
        <g key={v}>
          <line className="chart-grid" x1={PAD.left} x2={W - PAD.right} y1={y(v)} y2={y(v)} />
          <text className="chart-axis chart-tick" x={PAD.left - 10} y={y(v) + 4} textAnchor="end">
            {tickLabel(v)}
          </text>
        </g>
      ))}
      <path className="chart-area" d={areaPath ?? undefined} />
      <path className="chart-line" d={linePath ?? undefined} />
      <line
        className="chart-threshold"
        x1={PAD.left}
        x2={W - PAD.right}
        y1={thresholdY}
        y2={thresholdY}
        stroke="var(--danger)"
        strokeDasharray="5 4"
      />
      <text className="chart-axis chart-threshold-label" x={W - PAD.right} y={thresholdY - 5} textAnchor="end">
        {tr.history.thresholdLine}
      </text>
      <text className="chart-axis" x={PAD.left} y={H - 8}>
        {longDate(points[0].takenUtc)}
      </text>
      {points.length > 1 && (
        <text className="chart-axis" x={W - PAD.right} y={H - 8} textAnchor="end">
          {longDate(last.takenUtc)}
        </text>
      )}
      {points.map((p, i) => (
        <circle
          key={p.takenUtc + i}
          className={`chart-dot${i === points.length - 1 ? ' latest' : ''}`}
          cx={coords[i].x}
          cy={coords[i].y}
          r={i === points.length - 1 ? 5.5 : 3.5}
          ref={(el) => {
            dots.current[i] = el
          }}
          role="img"
          tabIndex={i === tabStop ? 0 : -1}
          aria-label={tr.history.pointLabel(longDate(p.takenUtc), p.usedBytes, p.kind)}
          onFocus={() => {
            setActive(i)
            setStop(i)
          }}
          onKeyDown={(e) => onKeyDown(e, i)}
          onBlur={() => setActive(null)}
          onMouseEnter={() => setActive(i)}
          onMouseLeave={() => setActive(null)}
        />
      ))}
      {tip && (
        <g className="chart-tip" pointerEvents="none">
          <rect x={tipX} y={tipY} width={tipW} height={22} rx={6} />
          <text x={tipX + tipW / 2} y={tipY + 15} textAnchor="middle">
            {tipText}
          </text>
        </g>
      )}
    </svg>
  )
}
