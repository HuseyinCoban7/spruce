import { BridgeError, type Bridge } from '../bridge'

// Test double for the WebView2 bridge: canned responses per method, recorded calls,
// multiple listeners per event (the shell and a screen may both subscribe), and emit().
type Responder = (params: any) => unknown // eslint-disable-line @typescript-eslint/no-explicit-any

export function fakeBridge(responses: Record<string, Responder> = {}) {
  const calls: Array<[string, unknown]> = []
  const listeners = new Map<string, Set<(data: unknown) => void>>()

  const bridge: Bridge = {
    call<T>(method: string, params?: object): Promise<T> {
      calls.push([method, params])
      return Promise.resolve().then(() => {
        const r = responses[method]
        if (!r) throw new BridgeError('unknown_method', method)
        const v = r(params)
        if (v instanceof Error) throw v
        return v as T
      })
    },
    onEvent(name, h) {
      let set = listeners.get(name)
      if (!set) listeners.set(name, (set = new Set()))
      set.add(h)
      return () => {
        set.delete(h)
      }
    },
  }

  return {
    bridge,
    calls,
    responses,
    callsTo: (method: string) => calls.filter(([m]) => m === method).length,
    listenerCount: (name: string) => listeners.get(name)?.size ?? 0,
    emit(name: string, data: unknown) {
      listeners.get(name)?.forEach((h) => h(data))
    },
  }
}
