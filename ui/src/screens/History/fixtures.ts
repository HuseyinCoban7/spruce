import type { HistoryView } from './types'

const GB = 1024 ** 3

export const EMPTY_VIEW: HistoryView = {
  points: [],
  usedBytes: null,
  freeBytes: null,
  lowSpaceThresholdBytes: 10 * GB,
  changeBytes: null,
  growth: [],
  growthFromUtc: null,
  growthToUtc: null,
  note: 'None',
}

export const GROWN_VIEW: HistoryView = {
  points: [
    { takenUtc: '2026-09-01T10:00:00Z', usedBytes: 400 * GB, totalBytes: 500 * GB, kind: 'Manual' },
    { takenUtc: '2026-10-01T10:00:00Z', usedBytes: 420 * GB, totalBytes: 500 * GB, kind: 'Scheduled' },
    { takenUtc: '2026-11-01T10:00:00Z', usedBytes: 450 * GB, totalBytes: 500 * GB, kind: 'Manual' },
  ],
  usedBytes: 450 * GB,
  freeBytes: 50 * GB,
  lowSpaceThresholdBytes: 10 * GB,
  changeBytes: 30 * GB,
  growth: [
    { path: 'C:\\Users\\Ali\\AppData\\Local\\Temp', deltaBytes: 8 * GB },
    { path: 'C:\\Games', deltaBytes: 4 * GB },
  ],
  growthFromUtc: '2026-10-01T10:00:00Z',
  growthToUtc: '2026-11-01T10:00:00Z',
  note: 'None',
}

export const SHRUNK_VIEW: HistoryView = { ...GROWN_VIEW, changeBytes: -5 * GB }
