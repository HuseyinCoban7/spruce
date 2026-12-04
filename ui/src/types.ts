/** Reply of `app.info`: the scanned volume and whether the app runs as administrator. */
export interface AppInfo {
  isElevated: boolean
  /** False for a copy outside Program Files (development build, old per-user install): it is never elevated. */
  canElevate: boolean
  /**
   * Why an elevated relaunch is refused (R34): 'notInstalled' (outside Program Files), 'unsafeEnvironment' (the
   * environment the elevated copy would get sets a variable that loads foreign code); null when it is allowed.
   */
  elevateBlocked?: 'notInstalled' | 'unsafeEnvironment' | null
  /** The variable behind 'unsafeEnvironment' (its name only); null when the environment could not be checked. */
  elevateBlockedVariable?: string | null
  volume: string
  freeBytes: number
  totalBytes: number
  /** Screen the host was asked to open at launch (from a notification), if any. */
  startScreen?: string | null
  /** True when the history database was corrupt and a fresh one was started. */
  historyReset?: boolean
}
