export type InstallScope = 'User' | 'Machine'
export type AppKind = 'Classic' | 'Store'
export type SizeSource = 'Measured' | 'Estimated' | 'Unknown'
export type BlockedReason = 'NoUninstaller' | 'NeedsAdmin' | 'OtherAccount'

export interface AppRow {
  id: string
  name: string
  publisher: string | null
  version: string | null
  sizeBytes: number | null
  sizeSource: SizeSource
  installedOn: string | null
  lastUsedOn: string | null
  kind: AppKind
  scope: InstallScope
  installFolder: string | null
  protection: { reason: string; rule: string; dependents: string[] } | null
  olderVersion: boolean
  canUninstall: boolean
  blockedReason: BlockedReason | null
}

export interface PendingSession {
  sessionId: string
  name: string
  step: string
}

export interface AppsListResult {
  generation: number
  elevated: boolean
  apps: AppRow[]
  pending: PendingSession[]
}

export type SortKey = 'size' | 'lastUsed' | 'installed'
export type Filter = 'all' | 'unused' | 'store'

const time = (iso: string | null) => (iso ? new Date(iso).getTime() : NaN)

/** Size: largest first. Last used: oldest first. Installed: newest first. Unknown values always last. */
export function sortApps(apps: AppRow[], key: SortKey): AppRow[] {
  const value = (a: AppRow) => (key === 'size' ? (a.sizeBytes ?? NaN) : time(key === 'lastUsed' ? a.lastUsedOn : a.installedOn))
  const sign = key === 'lastUsed' ? 1 : -1
  return [...apps].sort((a, b) => {
    const x = value(a)
    const y = value(b)
    if (Number.isNaN(x) !== Number.isNaN(y)) return Number.isNaN(x) ? 1 : -1
    const byValue = Number.isNaN(x) ? 0 : sign * (x - y)
    return byValue || a.name.localeCompare(b.name, 'tr')
  })
}

/** Not opened for `months` x 30 days. An unknown last-use date never counts as unused. */
export function isUnused(a: AppRow, months: number, now: Date): boolean {
  const last = time(a.lastUsedOn)
  if (Number.isNaN(last)) return false
  return now.getTime() - last >= months * 30 * 86_400_000
}
