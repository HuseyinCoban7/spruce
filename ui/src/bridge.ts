export interface Transport {
  post(msg: string): void
  onMessage(h: (msg: string) => void): void
}

export class BridgeError extends Error {
  code: string
  constructor(code: string, message: string) {
    super(message)
    this.name = 'BridgeError'
    this.code = code
  }
}

type Pending = { resolve: (v: never) => void; reject: (e: unknown) => void }

export function createBridge(t: Transport) {
  const pending = new Map<string, Pending>()
  const listeners = new Map<string, Set<(data: unknown) => void>>()
  let nextId = 1

  t.onMessage((raw) => {
    let msg: unknown
    try {
      msg = JSON.parse(raw)
    } catch {
      return
    }
    if (typeof msg !== 'object' || msg === null) return
    const m = msg as {
      id?: unknown
      result?: unknown
      error?: { code?: string; message?: string }
      event?: unknown
      data?: unknown
    }
    if (typeof m.event === 'string') {
      listeners.get(m.event)?.forEach((h) => h(m.data))
      return
    }
    if (typeof m.id !== 'string') return
    const p = pending.get(m.id)
    if (!p) return
    pending.delete(m.id)
    if (m.error) p.reject(new BridgeError(m.error.code ?? 'internal', m.error.message ?? ''))
    else p.resolve(m.result as never)
  })

  return {
    call<T>(method: string, params?: object): Promise<T> {
      const id = String(nextId++)
      return new Promise<T>((resolve, reject) => {
        pending.set(id, { resolve: resolve as (v: never) => void, reject })
        t.post(JSON.stringify({ id, method, params: params ?? {} }))
      })
    },
    onEvent(name: string, h: (data: any) => void): () => void { // eslint-disable-line @typescript-eslint/no-explicit-any
      let set = listeners.get(name)
      if (!set) listeners.set(name, (set = new Set()))
      set.add(h)
      return () => {
        set.delete(h)
      }
    },
  }
}

export type Bridge = ReturnType<typeof createBridge>

interface WebViewHost {
  postMessage(msg: string): void
  addEventListener(type: 'message', h: (e: { data: unknown }) => void): void
}

function defaultTransport(): Transport {
  const host = (window as unknown as { chrome?: { webview?: WebViewHost } }).chrome?.webview
  if (!host) {
    return {
      post: () => console.warn('[bridge] WebView2 not available; message dropped (browser dev mode).'),
      onMessage: () => {},
    }
  }
  return {
    post: (msg) => host.postMessage(msg),
    onMessage: (h) =>
      host.addEventListener('message', (e) => h(typeof e.data === 'string' ? e.data : JSON.stringify(e.data))),
  }
}

export const bridge: Bridge = createBridge(defaultTransport())
