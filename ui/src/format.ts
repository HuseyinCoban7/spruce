const UNITS = ['B', 'KB', 'MB', 'GB', 'TB']

const oneDecimal = (n: number) => n.toFixed(1).replace('.', ',')

export function formatBytes(n: number): string {
  if (!(n > 0)) return '0 B'
  let unit = 0
  let value = n
  while (value >= 1024 && unit < UNITS.length - 1) {
    value /= 1024
    unit++
  }
  if (unit === 0) return `${Math.round(value)} B`
  // 1023.99 KB would round to "1024,0 KB"; promote to the next unit instead.
  if (Number(value.toFixed(1)) >= 1024 && unit < UNITS.length - 1) {
    value /= 1024
    unit++
  }
  return `${oneDecimal(value)} ${UNITS[unit]}`
}

export function formatPercent(part: number, whole: number): string {
  if (!(whole > 0) || !(part > 0)) return '%0,0'
  const p = (part / whole) * 100
  return p < 0.1 ? '<%0,1' : `%${oneDecimal(p)}`
}

/** Middle-ellipsis: keeps the drive prefix and the tail of the path. */
export function shortenPath(path: string, max = 60): string {
  if (path.length <= max) return path
  const head = path.slice(0, 3)
  const tail = path.slice(path.length - (max - head.length - 1))
  return `${head}…${tail}`
}

const DAY = 86_400_000

/** "bugün", "dün", "3 gün önce", "8 ay önce", "1 yıl 2 ay önce". Dates in the future read as "bugün". */
export function relativeAge(iso: string, now: Date): string {
  const then = new Date(iso)
  const days = Math.floor((now.getTime() - then.getTime()) / DAY)
  if (days < 1) return 'bugün'
  if (days === 1) return 'dün'
  // Whole calendar months, one less when the day of month has not been reached yet.
  let months = (now.getFullYear() - then.getFullYear()) * 12 + now.getMonth() - then.getMonth()
  if (now.getDate() < then.getDate()) months--
  if (months < 1) return `${days} gün önce`
  const y = Math.floor(months / 12)
  const m = months % 12
  if (y === 0) return `${m} ay önce`
  return m === 0 ? `${y} yıl önce` : `${y} yıl ${m} ay önce`
}

/** "12.03.2025" */
export function shortDate(iso: string): string {
  const d = new Date(iso)
  const two = (n: number) => String(n).padStart(2, '0')
  return `${two(d.getDate())}.${two(d.getMonth() + 1)}.${d.getFullYear()}`
}
