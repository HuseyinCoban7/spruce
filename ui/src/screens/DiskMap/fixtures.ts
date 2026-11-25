import type { ChildItem, Listing } from './types'

const ZERO_BREAKDOWN = { categories: [0, 0, 0, 0, 0, 0, 0, 0, 0], ages: [0, 0, 0, 0, 0] }

export function item(name: string, parent: string, sizeBytes: number, extra: Partial<ChildItem> = {}): ChildItem {
  return {
    name,
    fullPath: parent.endsWith('\\') ? parent + name : `${parent}\\${name}`,
    sizeBytes,
    isDirectory: true,
    fileCount: 1,
    protection: null,
    isPersonal: false,
    lastUsedUtc: '2026-10-01T00:00:00.0000000Z',
    ...extra,
  }
}

export const ROOT_LISTING: Listing = {
  path: 'C:\\',
  sizeBytes: 1600,
  smallFilesBytes: 0,
  smallFilesCount: 0,
  breakdown: { categories: [0, 0, 0, 100, 700, 0, 200, 500, 100], ages: [300, 0, 200, 100, 1000] },
  items: [
    item('big.iso', 'C:\\', 700, { isDirectory: false }),
    item('Windows', 'C:\\', 400, { protection: { reason: 'System', contains: false, exact: false } }),
    item('Users', 'C:\\', 300, { isPersonal: true }),
    item('Tools', 'C:\\', 200, { protection: { reason: 'DevTool', contains: true, exact: false } }),
  ],
  rest: null,
}

export const USERS_LISTING: Listing = {
  path: 'C:\\Users',
  sizeBytes: 300,
  smallFilesBytes: 0,
  smallFilesCount: 0,
  breakdown: { categories: [0, 0, 0, 300, 0, 0, 0, 0, 0], ages: [300, 0, 0, 0, 0] },
  items: [item('docs', 'C:\\Users', 300)],
  rest: null,
}

export const EMPTY_LISTING: Listing = {
  path: 'C:\\Empty',
  sizeBytes: 0,
  smallFilesBytes: 0,
  smallFilesCount: 0,
  breakdown: ZERO_BREAKDOWN,
  items: [],
  rest: null,
}
