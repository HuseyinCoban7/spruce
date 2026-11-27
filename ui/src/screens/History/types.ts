export type Period = '1m' | '3m' | '1y' | 'all'

export type SnapshotKind = 'Manual' | 'Scheduled'

/** What `history.get` returns. Dates are ISO-8601 UTC strings. */
export interface HistoryView {
  points: Array<{ takenUtc: string; usedBytes: number; totalBytes: number; kind: SnapshotKind }>
  usedBytes: number | null
  freeBytes: number | null
  lowSpaceThresholdBytes: number
  changeBytes: number | null
  growth: Array<{ path: string; deltaBytes: number }>
  growthFromUtc: string | null
  growthToUtc: string | null
  note: 'None' | 'Single' | 'NoComparable'
}
