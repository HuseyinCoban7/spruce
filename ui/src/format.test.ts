import { describe, expect, test } from 'vitest'
import { formatBytes, formatPercent, relativeAge, shortDate, shortenPath } from './format'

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

describe('relativeAge / shortDate', () => {
  const now = new Date('2026-11-26T12:00:00Z')
  test('relativeAge', () => {
    expect(relativeAge('2026-11-26T08:00:00Z', now)).toBe('bugün')
    expect(relativeAge('2026-11-25T08:00:00Z', now)).toBe('dün')
    expect(relativeAge('2026-11-23T12:00:00Z', now)).toBe('3 gün önce')
    expect(relativeAge('2026-03-20T12:00:00Z', now)).toBe('8 ay önce')
    expect(relativeAge('2025-09-20T12:00:00Z', now)).toBe('1 yıl 2 ay önce')
    expect(relativeAge('2024-11-20T12:00:00Z', now)).toBe('2 yıl önce')
    expect(relativeAge('2027-01-01T12:00:00Z', now)).toBe('bugün')
  })
  test('shortDate', () => {
    expect(shortDate('2025-03-12T12:00:00Z')).toBe('12.03.2025')
  })
})
