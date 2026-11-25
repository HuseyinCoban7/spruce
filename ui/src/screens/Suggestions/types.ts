// Wire shapes of the suggestions.* bridge methods and clean.* events (Plan 2, Task 5 protocol).

export type Category = 'Leftovers' | 'Caches' | 'StaleFiles'

export const CATEGORIES: readonly Category[] = ['Leftovers', 'Caches', 'StaleFiles']

export type ReasonCode =
  | 'NotInstalled'
  | 'TempOld'
  | 'NpmCache'
  | 'PipCache'
  | 'GradleDistUnused'
  | 'GradleCacheUnused'
  | 'MavenUnused'
  | 'WindowsTemp'
  | 'StaleFile'

export interface SuggestionItem {
  id: string
  category: Category
  name: string
  fullPath: string
  sizeBytes: number
  /** ISO 8601 UTC, or null when unknown (e.g. the aggregated Temp entry). */
  lastUsedUtc: string | null
  reason: ReasonCode
  confidence: 'Certain' | 'Suspicious'
  defaultSelected: boolean
  isPersonal: boolean
  tooLargeForRecycleBin: boolean
  requiresAdmin: boolean
  /** Size could not be measured (Windows Temp without elevation): sizeBytes is 0 and is never shown or counted. */
  sizeUnknown: boolean
}

export interface SuggestionSet {
  computing: false
  generation: number
  recycleBin: { bytes: number; count: number }
  /** Room left in the Recycle Bin (capacity − contents), or null when unknown; absent from older hosts. */
  recycleBudgetBytes?: number | null
  items: SuggestionItem[]
}

/** Reply of `suggestions.get` (`no_scan` arrives as an error). */
export type SuggestionsReply = { computing: true } | SuggestionSet

export interface CleanProgress {
  done: number
  total: number
  name: string
}

/** Reason: changed | in_use | protected | too_large | bin_full | not_found | failed | admin | personal. */
export interface CleanSkip {
  name: string
  reason: string
}

export interface CleanDone {
  /** Bytes moved to the Recycle Bin (leftovers, stale files) plus bytes deleted (caches). */
  freedBytes: number
  cleaned: number
  skipped: CleanSkip[]
}

/**
 * Items the user may tick: the host refuses the rest (no room in the Recycle Bin, or admin needed). An item of unknown
 * size is never tickable either, so it can never reach a total.
 */
export const isSelectable = (i: SuggestionItem) => !i.tooLargeForRecycleBin && !i.requiresAdmin && !i.sizeUnknown

/** Initial selection of a fresh generation. Stale files are always opt-in, whatever the host says. */
export const isPreselected = (i: SuggestionItem) =>
  i.defaultSelected && isSelectable(i) && i.category !== 'StaleFiles' && !i.isPersonal
