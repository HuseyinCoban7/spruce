import type { JSX } from 'react'
import { formatBytes } from '../../format'
import { tr } from '../../strings/tr'

/** Five last-used buckets, newest to oldest; bar height is the bucket's share of the largest bucket. */
export function AgeHistogram({ ages }: { ages: number[] }): JSX.Element {
  const values = tr.diskMap.ages.map((_, i) => {
    const v = ages[i]
    return Number.isFinite(v) && v > 0 ? v : 0
  })
  const max = Math.max(0, ...values)

  return (
    <ol className="age-chart" aria-label={tr.diskMap.agesHeading}>
      {values.map((bytes, i) => {
        const pct = max > 0 ? Math.round((bytes / max) * 1000) / 10 : 0
        return (
          <li key={i} className="age-col">
            <span className="age-value">{formatBytes(bytes)}</span>
            <span className="age-plot" aria-hidden="true">
              <span
                className={bytes > 0 ? 'age-bar' : 'age-bar zero'}
                style={{ height: bytes > 0 ? `${pct}%` : undefined, background: `var(--age-${i})` }}
              />
            </span>
            <span className="age-label">{tr.diskMap.ages[i]}</span>
          </li>
        )
      })}
    </ol>
  )
}
