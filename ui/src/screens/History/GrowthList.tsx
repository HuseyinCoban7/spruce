import type { JSX } from 'react'
import { formatBytes, longDate } from '../../format'
import { tr } from '../../strings/tr'
import type { HistoryView } from './types'

/** Folders that grew the most between two scans; each row opens that folder in the disk map. */
export function GrowthList(props: {
  rows: HistoryView['growth']
  fromUtc: string | null
  toUtc: string | null
  onOpen(path: string): void
}): JSX.Element {
  const { rows, fromUtc, toUtc, onOpen } = props
  const max = Math.max(...rows.map((r) => r.deltaBytes), 1)

  return (
    <>
      <ul className="growth-list" aria-label={tr.history.growthTitle}>
        {rows.map((r) => (
          <li key={r.path}>
            <button type="button" className="growth-row" onClick={() => onOpen(r.path)}>
              <span className="growth-path" title={r.path}>
                {r.path}
              </span>
              <span className="growth-bar" aria-hidden="true">
                <span style={{ width: `${Math.max(2, (r.deltaBytes / max) * 100)}%` }} />
              </span>
              <span className="growth-delta">{'+' + formatBytes(r.deltaBytes)}</span>
            </button>
          </li>
        ))}
      </ul>
      {fromUtc && toUtc && <p className="panel-foot">{tr.history.compared(longDate(fromUtc), longDate(toUtc))}</p>}
    </>
  )
}
