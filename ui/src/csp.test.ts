import { expect, test } from 'vitest'
import html from '../index.html?raw'

// Spec §2.5 F6. The build copies index.html's head unchanged into wwwroot/index.html.
const CSP =
  "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; frame-src 'none'; object-src 'none'; base-uri 'none'"

test('index.html contains the CSP meta', () => {
  const doc = new DOMParser().parseFromString(html, 'text/html')
  const metas = doc.head.querySelectorAll('meta[http-equiv="Content-Security-Policy"]')
  expect(metas).toHaveLength(1)
  expect(metas[0].getAttribute('content')).toBe(CSP)
  // First in <head>, before anything it governs.
  expect(doc.head.querySelector('meta[http-equiv], link, script, style')).toBe(metas[0])
})
