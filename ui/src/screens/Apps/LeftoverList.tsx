import { useId } from 'react'
import { formatBytes, shortenPath } from '../../format'
import { LockIcon } from '../../shell/icons'
import { tr } from '../../strings/tr'
import { canSelectLeftover, LEFTOVER_GROUPS, type LeftoverRow } from './types'

const TAG_CLASS: Record<string, string> = { Suspicious: ' tag-warn', Protected: ' tag-lock', Personal: ' tag-personal' }

function noteLine(r: LeftoverRow): string | null {
  const n = r.note
  if (!n) return null
  if (n === 'user_data') return tr.uninstall.notes.user_data
  if (n === 'running') return tr.uninstall.notes.running
  if (n === 'inventory_unavailable') return tr.uninstall.notes.inventory_unavailable
  return r.label === 'Protected' ? tr.uninstall.notes.protectedBy(n) : tr.uninstall.notes.suspicious(n)
}

function Row({ row, checked, locked, onToggle }: { row: LeftoverRow; checked: boolean; locked: boolean; onToggle(): void }) {
  const id = useId()
  const note = noteLine(row)
  const isFile = row.kind === 'Folder' || row.kind === 'File'
  return (
    <li className={`sg-item${locked ? ' locked' : ''}`} aria-labelledby={id}>
      <input id={`${id}-box`} type="checkbox" className="check" aria-labelledby={id} checked={checked} disabled={locked} onChange={onToggle} />
      <div className="sg-main">
        <label id={id} htmlFor={`${id}-box`} className="sg-name" title={row.name}>
          {row.name}
        </label>
        {row.location && (
          <p className="sg-path" title={row.location}>
            {shortenPath(row.location, 70)}
          </p>
        )}
        <p className="sg-reason">
          <span>{tr.uninstall.reasons[row.reason] ?? tr.uninstall.reasonUnknown}</span>
        </p>
        <p className="sg-tags">
          <span className={`tag${TAG_CLASS[row.label] ?? ''}`}>
            {row.label === 'Personal' && <LockIcon />}
            {tr.uninstall.labels[row.label] ?? tr.uninstall.labelUnknown}
          </span>
          {row.requiresAdmin && <span className="tag tag-lock">{tr.review.admin}</span>}
        </p>
        {note && <p className="muted lo-note">{note}</p>}
      </div>
      <div className="sg-side">
        <span className="sg-size">
          {row.sizeBytes !== null ? formatBytes(row.sizeBytes) : isFile ? tr.review.sizeUnknown : tr.uninstall.kinds[row.kind] ?? ''}
        </span>
      </div>
    </li>
  )
}

/** Leftover rows in the three groups of the mockup; ticks feed the flow's selection. */
export function LeftoverList({
  items,
  selected,
  elevated,
  onToggle,
}: {
  items: LeftoverRow[]
  selected: ReadonlySet<string>
  elevated: boolean
  onToggle(id: string): void
}) {
  return (
    <>
      {LEFTOVER_GROUPS.map((g) => {
        const rows = items.filter((r) => r.group === g)
        if (rows.length === 0) return null
        return (
          <section key={g} className="lo-group">
            <h3 className="lo-grp">{tr.uninstall.groups[g]}</h3>
            <ul className="lo-list">
              {rows.map((r) => {
                const can = canSelectLeftover(r, elevated)
                return <Row key={r.id} row={r} locked={!can} checked={can && selected.has(r.id)} onToggle={() => onToggle(r.id)} />
              })}
            </ul>
          </section>
        )
      })}
    </>
  )
}
