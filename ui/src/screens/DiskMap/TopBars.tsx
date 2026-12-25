import { useId, type JSX } from 'react'
import { formatBytes, formatPercent } from '../../format'
import { LockIcon } from '../../shell/icons'
import { tr } from '../../strings/tr'
import { protectionView } from './protection'
import type { ChildItem, Rest } from './types'

const SHOWN = 10

interface Props {
  items: ChildItem[]
  rest?: Rest | null
  /** Size of the listed folder; each row shows its share of it. */
  parentBytes: number
  onOpen(item: ChildItem): void
  onExplorer(item: ChildItem): void
  onProtect(item: ChildItem): void
}

/** Bar length relative to the largest bar, as a CSS width that is never NaN. */
const width = (bytes: number, max: number) => (max > 0 && bytes > 0 ? `${Math.round((bytes / max) * 1000) / 10}%` : '0%')

/**
 * The ten largest children as horizontal bars plus one "Diğer" bar for everything else.
 * Read-only: folders drill down, every row can be shown in Explorer, folders that are not locked can be protected.
 */
export function TopBars({ items, rest, parentBytes, onOpen, onExplorer, onProtect }: Props): JSX.Element {
  const id = useId()
  const sorted = [...items].sort((a, b) => b.sizeBytes - a.sizeBytes)
  const top = sorted.slice(0, SHOWN)
  const tail = sorted.slice(SHOWN)
  const otherCount = tail.length + (rest?.count ?? 0)
  const otherBytes = tail.reduce((a, i) => a + i.sizeBytes, 0) + (rest?.sizeBytes ?? 0)
  const max = Math.max(0, otherBytes, ...top.map((i) => i.sizeBytes))

  return (
    <ul className="top-bars" aria-label={tr.diskMap.barsHeading}>
      {top.map((item, n) => {
        const prot = protectionView(item)
        const locked = prot?.locked ?? false
        const kind = locked ? 'locked' : item.isDirectory ? 'dir' : 'file'
        const figId = `${id}-${n}`
        const body = (
          <>
            <span className="tb-head">
              <span className="tb-name">{item.name}</span>
              <span className="tb-fig" id={figId}>
                <span className="tb-size">{formatBytes(item.sizeBytes)}</span>
                <span className="tb-pct">{formatPercent(item.sizeBytes, parentBytes)}</span>
              </span>
            </span>
            <span className="tb-track" aria-hidden="true">
              <span className={`tb-fill ${kind}`} style={{ width: width(item.sizeBytes, max) }} />
            </span>
          </>
        )
        return (
          <li key={item.fullPath} className={`tb-row ${kind}`}>
            {item.isDirectory ? (
              // Named by the folder alone; size and share are read as its description.
              <button
                type="button"
                className="tb-bar"
                title={item.name}
                aria-label={item.name}
                aria-describedby={figId}
                onClick={() => onOpen(item)}
              >
                {body}
              </button>
            ) : (
              <div className="tb-bar" title={item.name}>
                {body}
              </div>
            )}
            <span className="tb-actions">
              <button
                type="button"
                aria-label={tr.actions.forItem(tr.actions.explorer, item.name)}
                onClick={() => onExplorer(item)}
              >
                {tr.actions.explorer}
              </button>
              {item.isDirectory && !locked && (
                <button
                  type="button"
                  aria-label={tr.actions.forItem(tr.actions.protect, item.name)}
                  onClick={() => onProtect(item)}
                >
                  {tr.actions.protect}
                </button>
              )}
            </span>
            {prot &&
              (locked ? (
                <span className="tb-lock">
                  <LockIcon />
                  <span>{prot.text}</span>
                </span>
              ) : (
                <span className="tb-lock muted">{prot.text}</span>
              ))}
          </li>
        )
      })}
      {otherCount > 0 && (
        <li className="tb-row other">
          <div className="tb-bar">
            <span className="tb-head">
              <span className="tb-name">{tr.diskMap.others(otherCount)}</span>
              <span className="tb-fig">
                <span className="tb-size">{formatBytes(otherBytes)}</span>
                <span className="tb-pct">{formatPercent(otherBytes, parentBytes)}</span>
              </span>
            </span>
            <span className="tb-track" aria-hidden="true">
              <span className="tb-fill other" style={{ width: width(otherBytes, max) }} />
            </span>
          </div>
        </li>
      )}
    </ul>
  )
}
