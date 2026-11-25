export type ProtectionReason = 'System' | 'DevTool' | 'EnvironmentVariable' | 'DevConfig' | 'Wsl' | 'User'

export interface Protection {
  reason: ProtectionReason
  /** Not protected itself, but something protected lies inside. */
  contains: boolean
  /** Only this folder entry is protected (e.g. Users, Documents), not its contents. */
  exact: boolean
}

/** One child of the listed folder, as sent by `disk.children`. */
export interface ChildItem {
  name: string
  fullPath: string
  sizeBytes: number
  isDirectory: boolean
  fileCount: number
  protection: Protection | null
  isPersonal: boolean
  /** ISO-8601 UTC time the item (or, for a folder, its newest file) was last used; null when unknown. */
  lastUsedUtc: string | null
}

/** Bytes per file category (index 0–8, see `tr.diskMap.categories`) and per last-used age bucket (index 0–4). */
export interface Breakdown {
  categories: number[]
  ages: number[]
}

/** Children beyond the 200 the host sends: how many and how big together. */
export interface Rest {
  count: number
  sizeBytes: number
}

export interface Listing {
  path: string
  sizeBytes: number
  smallFilesBytes: number
  smallFilesCount: number
  breakdown: Breakdown
  /** At most 200, largest first. */
  items: ChildItem[]
  rest: Rest | null
}

export interface Crumb {
  name: string
  path: string
}
