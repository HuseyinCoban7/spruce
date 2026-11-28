import { tr } from '../strings/tr'

/** Grey placeholder rows shown while a list loads; screen readers get the loading text instead. */
export function Skeleton({ rows, height = 44 }: { rows: number; height?: number }) {
  return (
    <div className="skeleton">
      <div aria-hidden="true">
        {Array.from({ length: rows }, (_, i) => (
          <div key={i} className="skeleton-row" style={{ height }} />
        ))}
      </div>
      <span className="visually-hidden">{tr.common.loading}</span>
    </div>
  )
}
