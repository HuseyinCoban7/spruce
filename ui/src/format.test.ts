import { describe, expect, test } from 'vitest'
import { ageOf, formatBytes, formatPercent, shortDate, shortenPath } from './format'

describe('formatBytes', () => {
  test('formats with 1024 base and Turkish comma', () => {
    expect(formatBytes(0)).toBe('0 B')
    expect(formatBytes(512)).toBe('512 B')
    expect(formatBytes(1536)).toBe('1,5 KB')
    expect(formatBytes(1.5 * 1024 ** 3)).toBe('1,5 GB')
    expect(formatBytes(2 * 1024 ** 4)).toBe('2,0 TB')
  })
  test('does not render 1024,0 of a smaller unit', () => {
    expect(formatBytes(1024 * 1024 - 1)).toBe('1,0 MB')
  })
})

test('formatPercent', () => {
  expect(formatPercent(50, 200)).toBe('%25,0')
  expect(formatPercent(1, 100000)).toBe('<%0,1')
  expect(formatPercent(5, 0)).toBe('%0,0')
})

test('shortenPath keeps start and end', () => {
  expect(shortenPath('C:\\a', 20)).toBe('C:\\a')
  const s = shortenPath('C:\\Users\\someone\\AppData\\Local\\Temp\\deep\\file.bin', 24)
  expect(s.length).toBeLessThanOrEqual(24)
  expect(s.startsWith('C:\\')).toBe(true)
  expect(s.endsWith('file.bin')).toBe(true)
  expect(s).toContain('…')
})

describe('ageOf / shortDate', () => {
  const now = new Date(2026, 10, 26, 12, 0)
  const at = (y: number, m: number, d: number, h = 12) => new Date(y, m - 1, d, h).toISOString()
  test('ageOf', () => {
    expect(ageOf(at(2026, 11, 26, 8), now)).toEqual({ kind: 'today' })
    expect(ageOf(at(2026, 11, 25, 8), now)).toEqual({ kind: 'yesterday' })
    expect(ageOf(at(2026, 11, 23), now)).toEqual({ kind: 'days', days: 3 })
    expect(ageOf(at(2026, 3, 20), now)).toEqual({ kind: 'months', months: 8 })
    expect(ageOf(at(2025, 9, 20), now)).toEqual({ kind: 'years', years: 1, months: 2 })
    expect(ageOf(at(2024, 11, 20), now)).toEqual({ kind: 'years', years: 2, months: 0 })
    expect(ageOf(at(2027, 1, 1), now)).toEqual({ kind: 'today' })
  })
  test('counts calendar days, not 24-hour spans', () => {
    // 23:00 last night is "yesterday" at 00:30, although only 90 minutes passed.
    expect(ageOf(at(2026, 11, 25, 23), new Date(2026, 10, 26, 0, 30))).toEqual({ kind: 'yesterday' })
    expect(ageOf(at(2026, 11, 26, 0), new Date(2026, 10, 26, 23, 59))).toEqual({ kind: 'today' })
  })
  test('shortDate', () => {
    expect(shortDate('2025-03-12T12:00:00Z')).toBe('12.03.2025')
  })
})
