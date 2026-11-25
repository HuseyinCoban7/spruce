import type { SuggestionItem, SuggestionSet } from './types'

export const MB = 1024 ** 2
const DAY = 86_400_000

/** ISO timestamp `days` days before now (ages in reason lines are computed against the real clock). */
export const daysAgo = (days: number) => new Date(Date.now() - days * DAY - 60_000).toISOString()

let nextId = 1
export function item(over: Partial<SuggestionItem>): SuggestionItem {
  const id = over.id ?? `g1-${nextId++}`
  return {
    id,
    category: 'Leftovers',
    name: id,
    fullPath: `C:\\Users\\u\\AppData\\Roaming\\${over.name ?? id}`,
    sizeBytes: MB,
    lastUsedUtc: daysAgo(434),
    reason: 'NotInstalled',
    confidence: 'Certain',
    defaultSelected: true,
    isPersonal: false,
    tooLargeForRecycleBin: false,
    requiresAdmin: false,
    sizeUnknown: false,
    ...over,
  }
}

export const POSTMAN = item({ id: 'p', name: 'Postman', sizeBytes: 50 * MB })
export const ZOOM = item({ id: 'z', name: 'Zoom', sizeBytes: 30 * MB, confidence: 'Suspicious', defaultSelected: false })
export const HUGE = item({ id: 'h', name: 'HugeTool', sizeBytes: 900 * MB, tooLargeForRecycleBin: true })
export const ADMIN = item({
  id: 'a',
  name: 'OldVendor',
  fullPath: 'C:\\ProgramData\\OldVendor',
  sizeBytes: 70 * MB,
  requiresAdmin: true,
})
export const TEMP = item({
  id: 't',
  category: 'Caches',
  name: 'Temp',
  fullPath: 'C:\\Users\\u\\AppData\\Local\\Temp',
  sizeBytes: 200 * MB,
  lastUsedUtc: null,
  reason: 'TempOld',
})
export const NPM = item({
  id: 'n',
  category: 'Caches',
  name: 'npm',
  fullPath: 'C:\\Users\\u\\AppData\\Local\\npm-cache',
  sizeBytes: 100 * MB,
  lastUsedUtc: null,
  reason: 'NpmCache',
})
/** Windows Temp seen without elevation: size unknown, admin needed (the host never preselects it; the UI must not either). */
export const WINTEMP = item({
  id: 'w',
  category: 'Caches',
  name: 'Windows Temp',
  fullPath: 'C:\\Windows\\Temp',
  // Non-zero on purpose: an unknown size must never reach a total, whatever number the item carries.
  sizeBytes: 999 * MB,
  lastUsedUtc: null,
  reason: 'WindowsTemp',
  defaultSelected: true,
  requiresAdmin: true,
  sizeUnknown: true,
})
export const ISO = item({
  id: 'i',
  category: 'StaleFiles',
  name: 'old.iso',
  fullPath: 'C:\\Users\\u\\Downloads\\old.iso',
  sizeBytes: 4096 * MB,
  lastUsedUtc: daysAgo(467),
  reason: 'StaleFile',
  defaultSelected: false,
  isPersonal: true,
})

export const SET: SuggestionSet = {
  computing: false,
  generation: 1,
  recycleBin: { bytes: 300 * MB, count: 3 },
  items: [POSTMAN, ZOOM, HUGE, ADMIN, TEMP, NPM, ISO],
}
