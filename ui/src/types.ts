/** Reply of `app.info`: the scanned volume and whether the app runs as administrator. */
export interface AppInfo {
  isElevated: boolean
  /** False for a copy outside Program Files (development build, old per-user install): it is never elevated. */
  canElevate: boolean
  volume: string
  freeBytes: number
  totalBytes: number
  /** Screen the host was asked to open at launch (from a notification), if any. */
  startScreen?: string | null
  /** True when the history database was corrupt and a fresh one was started. */
  historyReset?: boolean
}
