import type { Listing } from './types'

export const ROOT_LISTING: Listing = {
  path: 'C:\\',
  sizeBytes: 1600,
  smallFilesBytes: 0,
  smallFilesCount: 0,
  items: [
    { name: 'big.iso', fullPath: 'C:\\big.iso', sizeBytes: 800, isDirectory: false, fileCount: 1, protection: null, isPersonal: false },
    { name: 'Windows', fullPath: 'C:\\Windows', sizeBytes: 500, isDirectory: true, fileCount: 2, protection: { reason: 'System', contains: false }, isPersonal: false },
    { name: 'Users', fullPath: 'C:\\Users', sizeBytes: 300, isDirectory: true, fileCount: 1, protection: { reason: 'DevTool', contains: true }, isPersonal: true },
  ],
}
