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

/** Lower-cased for searching, with İ, I, ı and i all the same letter: "ıntel" finds "INTEL". */
export function foldText(s: string): string {
  return s.toLocaleLowerCase('tr-TR').replaceAll('ı', 'i')
}

/** Middle-ellipsis: keeps the drive prefix and the tail of the path. */
export function shortenPath(path: string, max = 60): string {
  if (path.length <= max) return path
  const head = path.slice(0, 3)
  const tail = path.slice(path.length - (max - head.length - 1))
  return `${head}…${tail}`
}

const DAY = 86_400_000

export type Age =
  | { kind: 'today' }
  | { kind: 'yesterday' }
  | { kind: 'days'; days: number }
  | { kind: 'months'; months: number }
  | { kind: 'years'; years: number; months: number }

const startOfDay = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate())

/** How long ago, in calendar days (local time) and then whole months. Dates in the future count as today. */
export function ageOf(iso: string, now: Date): Age {
  const then = new Date(iso)
  const days = Math.round((startOfDay(now).getTime() - startOfDay(then).getTime()) / DAY)
  if (days < 1) return { kind: 'today' }
  if (days === 1) return { kind: 'yesterday' }
  // Whole calendar months, one less when the day of month has not been reached yet.
  let months = (now.getFullYear() - then.getFullYear()) * 12 + now.getMonth() - then.getMonth()
  if (now.getDate() < then.getDate()) months--
  if (months < 1) return { kind: 'days', days }
  if (months < 12) return { kind: 'months', months }
  return { kind: 'years', years: Math.floor(months / 12), months: months % 12 }
}

/** "12.03.2025" */
export function shortDate(iso: string): string {
  const d = new Date(iso)
  const two = (n: number) => String(n).padStart(2, '0')
  return `${two(d.getDate())}.${two(d.getMonth() + 1)}.${d.getFullYear()}`
}

/** "12 Mart 2025" (Turkish, local time). */
export function longDate(iso: string): string {
  return new Date(iso).toLocaleDateString('tr-TR', { day: 'numeric', month: 'long', year: 'numeric' })
}
