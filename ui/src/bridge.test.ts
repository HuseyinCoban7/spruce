import { describe, expect, test } from 'vitest'
import { BridgeError, createBridge, type Transport } from './bridge'

function fakeTransport() {
  const sent: string[] = []
  let handler: (m: string) => void = () => {}
  const t: Transport = { post: (m) => sent.push(m), onMessage: (h) => (handler = h) }
  return { t, sent, feed: (o: unknown) => handler(typeof o === 'string' ? o : JSON.stringify(o)) }
}

describe('bridge', () => {
  test('call resolves matching id and rejects on error', async () => {
    const f = fakeTransport()
    const b = createBridge(f.t)
    const ok = b.call<{ a: number }>('app.info', { x: 1 })
    const req = JSON.parse(f.sent[0])
    expect(req).toMatchObject({ method: 'app.info', params: { x: 1 } })
    expect(typeof req.id).toBe('string')
    f.feed({ id: req.id, result: { a: 1 } })
    await expect(ok).resolves.toEqual({ a: 1 })

    const bad = b.call('disk.children', { path: 'C:\\' })
    const req2 = JSON.parse(f.sent[1])
    f.feed({ id: req2.id, error: { code: 'no_scan', message: 'No scan result yet' } })
    const err = await bad.catch((e: unknown) => e)
    expect(err).toBeInstanceOf(BridgeError)
    expect((err as BridgeError).code).toBe('no_scan')
  })

  test('responses with unknown id are ignored', async () => {
    const f = fakeTransport()
    const b = createBridge(f.t)
    let settled = false
    void b.call('app.info').finally(() => (settled = true))
    expect(() => {
      f.feed({ id: 'nope', result: {} })
      f.feed({ id: null, error: { code: 'bad_request', message: 'Malformed JSON' } })
      f.feed('not json')
    }).not.toThrow()
    await Promise.resolve()
    expect(settled).toBe(false)
  })

  test('events reach subscribers until unsubscribed', () => {
    const f = fakeTransport()
    const b = createBridge(f.t)
    const got: unknown[] = []
    const off = b.onEvent('scan.progress', (d) => got.push(d))
    f.feed({ event: 'scan.progress', data: { filesSeen: 1 } })
    off()
    f.feed({ event: 'scan.progress', data: { filesSeen: 2 } })
    expect(got).toEqual([{ filesSeen: 1 }])
  })
})
