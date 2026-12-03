export type InstallScope = 'User' | 'Machine'
export type AppKind = 'Classic' | 'Store'
export type SizeSource = 'Measured' | 'Estimated' | 'Unknown'
export type BlockedReason = 'NoUninstaller' | 'NeedsAdmin' | 'OtherAccount' | 'Self' | 'UserScopeElevated'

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
  /** The program's other registrations, merged into this row. */
  alsoRegisteredAs: { name: string; kind: AppKind }[]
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

/** The size to show, or null when nobody could measure it (shown as "bilinmiyor", never as 0 B). */
export const knownSize = (a: Pick<AppRow, 'sizeBytes' | 'sizeSource'>): number | null =>
  a.sizeSource === 'Unknown' ? null : a.sizeBytes

/** Size: largest first. Last used: oldest first. Installed: newest first. Unknown values always last. */
export function sortApps(apps: AppRow[], key: SortKey): AppRow[] {
  const value = (a: AppRow) => (key === 'size' ? (knownSize(a) ?? NaN) : time(key === 'lastUsed' ? a.lastUsedOn : a.installedOn))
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

export type LeftoverGroup = 'Files' | 'Registry' | 'Other'
export type LeftoverKind = 'Folder' | 'File' | 'RegKey' | 'RegValue' | 'Shortcut' | 'Task' | 'Service'
export type LeftoverLabel = 'Certain' | 'Cache' | 'Personal' | 'Suspicious' | 'Protected'

export interface LeftoverRow {
  id: string
  group: LeftoverGroup
  kind: LeftoverKind
  name: string
  location: string
  sizeBytes: number | null
  label: LeftoverLabel
  /** PascalCase LeftoverReason of the host. */
  reason: string
  selectable: boolean
  defaultSelected: boolean
  requiresAdmin: boolean
  isPersonalFolder: boolean
  /** "user_data", "running", "inventory_unavailable", or the name of a protection rule / another program. */
  note: string | null
}

export type UninstallOutcome = 'Removed' | 'StillInstalled' | 'StoppedWaiting' | 'NeedsAdmin' | 'UninstallerMissing' | 'Failed'

export interface LeftoversDone {
  recycledBytes: number
  cleaned: number
  backedUp: number
  skipped: { id: string; name: string; reason: string }[]
  kept: { name: string; sizeBytes: number | null }[]
}

/** A row can be ticked unless the host locks it, it is protected or it needs administrator rights the app does not have. */
export const canSelectLeftover = (r: LeftoverRow, elevated: boolean) =>
  r.selectable && r.label !== 'Protected' && (!r.requiresAdmin || elevated)

/** Only sure and cache rows are ever pre-ticked, whatever the host says. */
export const preTicked = (r: LeftoverRow, elevated: boolean) =>
  r.defaultSelected && (r.label === 'Certain' || r.label === 'Cache') && canSelectLeftover(r, elevated)

export const LEFTOVER_GROUPS: readonly LeftoverGroup[] = ['Files', 'Registry', 'Other']
