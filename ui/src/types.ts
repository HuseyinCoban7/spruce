/** Reply of `app.info`: the scanned volume and whether the app runs as administrator. */
export interface AppInfo {
  isElevated: boolean
  volume: string
  freeBytes: number
  totalBytes: number
}
