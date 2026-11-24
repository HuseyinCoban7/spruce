import { hierarchy, treemap, treemapSquarify } from 'd3-hierarchy'
import { useMemo } from 'react'
import { formatBytes } from '../../format'
import { tr } from '../../strings/tr'
import { protectionText } from './protection'
import type { DiskItem } from './types'

const W = 960
const H = 360

interface Props {
  items: DiskItem[]
  onOpen: (item: DiskItem) => void
  /** fullPath of the item being sent to the Recycle Bin; its tile is not clickable meanwhile. */
  pendingPath?: string | null
}

export default function Treemap({ items, onOpen, pendingPath = null }: Props) {
  const tiles = useMemo(() => {
    const sized = items.filter((i) => i.sizeBytes > 0)
    if (sized.length === 0) return []
    const root = hierarchy<{ item?: DiskItem; children?: { item: DiskItem }[] }>({
      children: sized.map((item) => ({ item })),
    })
      .sum((d) => d.item?.sizeBytes ?? 0)
      .sort((a, b) => (b.value ?? 0) - (a.value ?? 0))
    treemap<typeof root.data>().tile(treemapSquarify).size([W, H]).paddingInner(2).round(true)(root)
    return (root.leaves() as unknown as { x0: number; y0: number; x1: number; y1: number; data: { item: DiskItem } }[]).map(
      (l) => ({ item: l.data.item, x: l.x0, y: l.y0, w: l.x1 - l.x0, h: l.y1 - l.y0 }),
    )
  }, [items])

  return (
    <svg className="treemap" viewBox={`0 0 ${W} ${H}`} role="group" aria-label={tr.diskMap.treemapLabel}>
      {tiles.map(({ item, x, y, w, h }) => {
        const locked = protectionText(item) !== null
        const kind = locked ? 'locked' : item.isDirectory ? 'dir' : 'file'
        const clickable = item.isDirectory && item.fullPath !== pendingPath
        const label = `${item.name} – ${formatBytes(item.sizeBytes)}`
        return (
          <g
            key={item.fullPath}
            className={`tile ${kind}${clickable ? ' clickable' : ''}`}
            transform={`translate(${x},${y})`}
            role={clickable ? 'button' : 'img'}
            aria-label={label}
            tabIndex={clickable ? 0 : undefined}
            onClick={clickable ? () => onOpen(item) : undefined}
            onKeyDown={
              clickable
                ? (e) => {
                    if (e.key === 'Enter' || e.key === ' ') {
                      e.preventDefault()
                      onOpen(item)
                    }
                  }
                : undefined
            }
          >
            <title>{label}</title>
            <rect width={w} height={h} rx={6} />
            {w > 80 && h > 34 && (
              <text x={8} y={20} aria-hidden="true">
                {locked ? `${tr.item.lock} ` : ''}
                {clip(item.name, Math.floor((w - 16) / 7.5))}
                <tspan x={8} dy={16} className="sub">
                  {formatBytes(item.sizeBytes)}
                </tspan>
              </text>
            )}
          </g>
        )
      })}
    </svg>
  )
}

function clip(s: string, max: number) {
  return s.length > max ? `${s.slice(0, Math.max(1, max - 1))}…` : s
}
