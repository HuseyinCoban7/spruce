import { vi } from 'vitest'
import type { UninstallApi } from '../../shell/useUninstall'
import type { AppRow, AppsListResult, LeftoverRow } from './types'

export const MB = 1024 ** 2
export const GB = 1024 ** 3

// Tests pin the clock to this day.
export const NOW = new Date('2026-11-26T12:00:00Z')

export function app(id: string, name: string, extra: Partial<AppRow> = {}): AppRow {
  return {
    id,
    name,
    publisher: null,
    version: null,
    sizeBytes: null,
    sizeSource: 'Measured',
    installedOn: null,
    lastUsedOn: null,
    kind: 'Classic',
    scope: 'User',
    installFolder: null,
    protection: null,
    olderVersion: false,
    canUninstall: true,
    blockedReason: null,
    alsoRegisteredAs: [],
    ...extra,
  }
}

export const DISCORD = app('discord', 'Discord', {
  publisher: 'Discord Inc.',
  version: '1.0.9172',
  sizeBytes: 1.9 * GB,
  installedOn: '2025-03-12T09:00:00Z',
  lastUsedOn: '2026-11-23T09:00:00Z',
  installFolder: 'C:\\Users\\test\\AppData\\Local\\Discord',
})

export const JAVA = app('java11', 'Java 11 (JDK)', {
  publisher: 'Eclipse Adoptium',
  version: '11.0.21',
  sizeBytes: 310 * MB,
  installedOn: '2023-06-10T09:00:00Z',
  scope: 'Machine',
  installFolder: 'C:\\Program Files\\Eclipse Adoptium\\jdk-11',
  protection: { reason: 'JDK', rule: 'DevTool', dependents: ['JAVA_HOME', 'PATH'] },
  olderVersion: true,
})

export const ZOOM = app('zoom', 'Zoom', {
  publisher: 'Zoom Video',
  version: '6.2.0',
  sizeBytes: 420 * MB,
  sizeSource: 'Estimated',
  installedOn: '2024-01-15T09:00:00Z',
  lastUsedOn: '2026-03-20T09:00:00Z', // 8 months before NOW
  installFolder: 'C:\\Users\\test\\AppData\\Roaming\\Zoom',
})

export const POSTMAN = app('postman', 'Postman', {
  publisher: 'Postman Inc.',
  version: '11.1.0',
  sizeBytes: 380 * MB,
  installedOn: '2024-09-05T09:00:00Z',
  lastUsedOn: '2026-11-23T09:00:00Z',
})

export const SPOTIFY = app('spotify', 'Spotify', {
  publisher: 'Spotify AB',
  version: '1.2.40',
  sizeBytes: 290 * MB,
  installedOn: '2025-05-20T09:00:00Z',
  lastUsedOn: '2026-11-25T09:00:00Z',
  kind: 'Store',
})

export const SEVENZIP = app('7zip', '7-Zip', {
  publisher: 'Igor Pavlov',
  version: '24.08',
  sizeBytes: 5 * MB,
  installedOn: '2025-01-02T09:00:00Z',
  lastUsedOn: '2026-11-01T09:00:00Z',
  scope: 'Machine',
  installFolder: 'C:\\Program Files\\7-Zip',
  canUninstall: false,
  blockedReason: 'NeedsAdmin',
})

export const APPS = [DISCORD, JAVA, ZOOM, POSTMAN, SPOTIFY, SEVENZIP]

export const listResult = (apps: AppRow[] = APPS, extra: Partial<AppsListResult> = {}): AppsListResult => ({
  generation: 1,
  elevated: false,
  apps,
  pending: [],
  ...extra,
})

export function leftover(id: string, name: string, extra: Partial<LeftoverRow> = {}): LeftoverRow {
  return {
    id,
    group: 'Files',
    kind: 'Folder',
    name,
    location: `C:\\Users\\test\\AppData\\${name}`,
    sizeBytes: 10 * MB,
    label: 'Certain',
    reason: 'InstallFolder',
    selectable: true,
    defaultSelected: true,
    requiresAdmin: false,
    isPersonalFolder: false,
    note: null,
    ...extra,
  }
}

export const LEFTOVERS: LeftoverRow[] = [
  leftover('f1', 'Discord', { sizeBytes: 840 * MB }),
  leftover('f2', 'Cache', { label: 'Cache', reason: 'CacheSubfolder', sizeBytes: 410 * MB }),
  leftover('f3', 'discord (ayarlar)', { label: 'Personal', reason: 'RoamingSettings', defaultSelected: false, sizeBytes: 38 * MB, note: 'user_data' }),
  leftover('f4', 'Discord Inc', { label: 'Suspicious', reason: 'EmptyPublisher', defaultSelected: false, sizeBytes: 2 * MB, note: 'Other Inc' }),
  leftover('f5', 'Electron', { label: 'Protected', selectable: false, defaultSelected: false, note: 'Electron (ortak)' }),
  leftover('r1', 'HKCU\\Software\\Discord', { group: 'Registry', kind: 'RegKey', location: '', sizeBytes: null }),
  leftover('o1', 'Discord.lnk', { group: 'Other', kind: 'Shortcut', reason: 'DanglingShortcut', sizeBytes: null }),
  leftover('o2', 'DiscordUpdater', { group: 'Other', kind: 'Service', requiresAdmin: true, defaultSelected: false, sizeBytes: null }),
]

/** An UninstallApi in the idle state with spies for every method (for screens that only render it). */
export const idleUninstall = (): UninstallApi => ({
  state: { phase: 'idle' },
  begin: vi.fn(),
  cancel: vi.fn(),
  start: vi.fn(),
  stopWaiting: vi.fn(),
  openPending: vi.fn(),
  clean: vi.fn(),
  dismiss: vi.fn(),
  openBackupFolder: vi.fn(),
  close: vi.fn(),
})
