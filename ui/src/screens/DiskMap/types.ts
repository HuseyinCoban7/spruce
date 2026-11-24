export type ProtectionReason = 'System' | 'DevTool' | 'EnvironmentVariable' | 'DevConfig' | 'Wsl' | 'User'

export interface Protection {
  reason: ProtectionReason
  contains: boolean
}

export interface DiskItem {
  name: string
  fullPath: string
  sizeBytes: number
  isDirectory: boolean
  fileCount: number
  protection: Protection | null
  isPersonal: boolean
}

export interface Listing {
  path: string
  sizeBytes: number
  smallFilesBytes: number
  smallFilesCount: number
  items: DiskItem[]
}

export interface AppInfo {
  isElevated: boolean
  volume: string
  freeBytes: number
  totalBytes: number
}

export interface Crumb {
  name: string
  path: string
}
