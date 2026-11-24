import { formatBytes, formatPercent } from '../../format'
import { tr } from '../../strings/tr'
import { protectionText } from './protection'
import type { DiskItem } from './types'

interface Props {
  items: DiskItem[]
  parentBytes: number
  onOpen: (item: DiskItem) => void
  onExplorer: (item: DiskItem) => void
  onRecycle: (item: DiskItem) => void
  onProtect: (item: DiskItem) => void
  /** fullPath of the item being sent to the Recycle Bin; while set, no other recycle can start. */
  pendingPath?: string | null
}

export default function ItemList({ items, parentBytes, onOpen, onExplorer, onRecycle, onProtect, pendingPath = null }: Props) {
  const recycling = pendingPath !== null
  return (
    <ul className="items" aria-label={tr.diskMap.listHeading}>
      {items.map((item) => {
        const reason = protectionText(item)
        const busy = item.fullPath === pendingPath
        return (
          <li key={item.fullPath} className={busy ? 'item busy' : 'item'} aria-label={item.name} aria-busy={busy || undefined}>
            <div className="item-main">
              {item.isDirectory ? (
                <button type="button" className="link name" disabled={busy} onClick={() => onOpen(item)}>
                  {item.name}
                </button>
              ) : (
                <span className="name">{item.name}</span>
              )}
              <span className="meta">
                {item.isDirectory ? tr.item.folder : tr.item.file} · {tr.item.files(item.fileCount)}
                {item.isPersonal && <span className="tag">{tr.item.personalTag}</span>}
                {busy && <span className="busy-label">{tr.actions.sending}</span>}
              </span>
              {reason && (
                <span className="lock">
                  <span aria-hidden="true">{tr.item.lock}</span> <span>{reason}</span>
                </span>
              )}
            </div>
            <span className="size">{formatBytes(item.sizeBytes)}</span>
            <span className="pct">{formatPercent(item.sizeBytes, parentBytes)}</span>
            <div className="actions">
              <button
                type="button"
                disabled={busy}
                aria-label={tr.actions.forItem(tr.actions.explorer, item.name)}
                onClick={() => onExplorer(item)}
              >
                {tr.actions.explorer}
              </button>
              {!reason && (
                <>
                  <button
                    type="button"
                    disabled={busy}
                    aria-label={tr.actions.forItem(tr.actions.protect, item.name)}
                    onClick={() => onProtect(item)}
                  >
                    {tr.actions.protect}
                  </button>
                  <button
                    type="button"
                    className="danger"
                    disabled={recycling}
                    aria-label={tr.actions.forItem(tr.actions.recycle, item.name)}
                    onClick={() => onRecycle(item)}
                  >
                    {tr.actions.recycle}
                  </button>
                </>
              )}
            </div>
          </li>
        )
      })}
    </ul>
  )
}
