/// <reference types="node" />
import { existsSync, readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { expect, test } from 'vitest'
import source from '../index.html?raw'

// Spec §2.5 F6.
const CSP =
  "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; frame-src 'none'; object-src 'none'; base-uri 'none'"

// The build output (`npm run build` writes it; absent in a fresh clone, then only the source is checked).
const builtPath = resolve(__dirname, '../../src/PcCleaner.App/wwwroot/index.html')
const built = existsSync(builtPath) ? [readFileSync(builtPath, 'utf8')] : []

function expectCsp(html: string) {
  const doc = new DOMParser().parseFromString(html, 'text/html')
  const metas = doc.head.querySelectorAll('meta[http-equiv="Content-Security-Policy"]')
  expect(metas).toHaveLength(1)
  expect(metas[0].getAttribute('content')).toBe(CSP)
  // First in <head>, before anything it governs.
  expect(doc.head.querySelector('meta[http-equiv], link, script, style')).toBe(metas[0])
}

test('index.html contains the CSP meta', () => expectCsp(source))

test.runIf(built.length > 0)('the built index.html contains the CSP meta and no inline script or style', () => {
  expectCsp(built[0])
  const doc = new DOMParser().parseFromString(built[0], 'text/html')
  expect([...doc.querySelectorAll('script')].every((s) => s.src !== '' && s.textContent === '')).toBe(true)
  expect(doc.querySelectorAll('style')).toHaveLength(0)
})
