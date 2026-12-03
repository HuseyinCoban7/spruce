import type { CSSProperties } from 'react'
import { ageOf, formatBytes } from '../../format'
import { tr } from '../../strings/tr'
import { isUnused, knownSize, type AppRow } from './types'

/** The row's size, or "bilinmiyor" when nobody could measure it (never 0 B). */
function sizeText(a: AppRow): string {
  const size = knownSize(a)
  return size === null ? tr.apps.unknown : formatBytes(size)
}

/** Stable tone per name, so a program keeps its colour across sorts and reloads. */
function toneOf(name: string): string {
  let h = 0
  for (const ch of name) h = (h * 31 + ch.codePointAt(0)!) % 360
  return `hsl(${h} 48% 40%)`
}

/** The program's own icon when the host delivered one, else a coloured initial. 30 px in the list, 48 px large. */
export function AppIcon({ name, src, large }: { name: string; src?: string; large?: boolean }) {
  const size = large ? 48 : 30
  if (src) return <img className={`ap-ico${large ? ' large' : ''}`} src={src} alt="" width={size} height={size} />
  return (
    <span className={`ap-ico${large ? ' large' : ''}`} style={{ background: toneOf(name) } as CSSProperties} aria-hidden="true">
      {[...name.trim()][0]?.toLocaleUpperCase('tr-TR') ?? '?'}
    </span>
  )
}

export function AppList(props: {
  apps: AppRow[]
  selectedId: string | null
  months: number
  now: Date
  elevated: boolean
  icons: Record<string, string>
  onSelect(id: string): void
}) {
  const { apps, selectedId, months, now, elevated, icons, onSelect } = props
  return (
    <ul className="ap-list" aria-label={tr.apps.listLabel}>
      {apps.map((a) => (
        <li key={a.id}>
          <button
            type="button"
            className={`ap-row${a.id === selectedId ? ' sel' : ''}`}
            data-name={a.name}
            data-id={a.id}
            aria-pressed={a.id === selectedId}
            onClick={() => onSelect(a.id)}
          >
            <AppIcon name={a.name} src={icons[a.id]} />
            <span className="ap-main">
              <span className="ap-name">
                <span className="ap-title">{a.name}</span>
                {a.protection && <span className="ap-tag lock">{tr.apps.tagProtected}</span>}
                {a.olderVersion && <span className="ap-tag old">{tr.apps.tagOlder}</span>}
                {a.kind === 'Store' && <span className="ap-tag info">{tr.apps.tagStore}</span>}
                {a.blockedReason === 'NeedsAdmin' && !elevated && <span className="ap-tag info">{tr.apps.tagAdmin}</span>}
                {isUnused(a, months, now) && <span className="ap-tag idle">{tr.apps.tagUnused(months)}</span>}
              </span>
              <span className="ap-sub">
                {a.publisher ?? tr.apps.unknownPublisher} · {a.lastUsedOn ? tr.apps.age(ageOf(a.lastUsedOn, now)) : tr.apps.unknown}
              </span>
            </span>
            <span className="ap-size">{sizeText(a)}</span>
          </button>
        </li>
      ))}
    </ul>
  )
}
