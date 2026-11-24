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
