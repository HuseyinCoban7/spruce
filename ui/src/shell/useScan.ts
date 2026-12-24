import { useCallback, useEffect, useRef, useState } from 'react'
import { BridgeError, type Bridge } from '../bridge'
import { errorText } from '../errorText'

export interface ScanDone {
  rootPath: string
  totalBytes: number
  elapsedMs: number
  scannerName: string
  skippedCount: number
  fallbackReason?: string | null
}

export type ScanState = {
  /** cancelled: the user stopped it and there is no earlier result to go back to. */
  phase: 'idle' | 'scanning' | 'done' | 'failed' | 'cancelled'
  filesSeen: number
  bytesSeen: number
  currentPath?: string
  done?: ScanDone
  error?: string
  /** Reason the fast (MFT) scan gave up while the folder-walk fallback runs. */
  fallback?: string
}

interface Progress {
  filesSeen: number
  bytesSeen: number
  currentPath: string
}

const IDLE: ScanState = { phase: 'idle', filesSeen: 0, bytesSeen: 0 }
const SCANNING: ScanState = { phase: 'scanning', filesSeen: 0, bytesSeen: 0 }

/** Owns the one disk scan of the app session: starts it once on mount and tracks the scan.* events. */
export function useScan(bridge: Bridge): { state: ScanState; start(): void; cancel(): void } {
  const [state, setState] = useState<ScanState>(IDLE)
  // Survives StrictMode's simulated unmount/remount, so the auto-start happens exactly once.
  const autoStarted = useRef(false)
  // The host keeps the last finished scan when a newer one is cancelled.
  const lastDone = useRef<ScanDone | undefined>(undefined)

  const start = useCallback(() => {
    // Keep live counters if a scan is already running; otherwise begin from zero.
    setState((s) => (s.phase === 'scanning' ? s : SCANNING))
    bridge.call('scan.start').catch((e: unknown) => {
      // The host is already scanning (second start, page reload): keep following its events.
      if (e instanceof BridgeError && e.code === 'scan_busy') return
      setState((s) => ({ ...s, phase: 'failed', error: errorText(e) }))
    })
  }, [bridge])

  // The state changes with scan.cancelled; a scan that is already finishing sends scan.done instead.
  const cancel = useCallback(() => {
    bridge.call('scan.cancel').catch(() => {})
  }, [bridge])

  useEffect(() => {
    // Subscribe first so no event between scan.start and its reply is lost.
    const offs = [
      bridge.onEvent('scan.progress', (d: Progress) =>
        setState((s) => ({ ...s, phase: 'scanning', filesSeen: d.filesSeen, bytesSeen: d.bytesSeen, currentPath: d.currentPath })),
      ),
      // The folder-walk fallback restarts the counters.
      bridge.onEvent('scan.fallback', (d: { reason: string }) => setState({ ...SCANNING, fallback: d.reason })),
      bridge.onEvent('scan.done', (d: ScanDone) => {
        lastDone.current = d
        setState((s) => ({ ...s, phase: 'done', done: d, error: undefined, fallback: undefined }))
      }),
      bridge.onEvent('scan.cancelled', () =>
        setState({ ...IDLE, phase: lastDone.current ? 'done' : 'cancelled', done: lastDone.current }),
      ),
      bridge.onEvent('scan.failed', (d: { message: string }) =>
        setState((s) => ({ ...s, phase: 'failed', error: d.message, fallback: undefined })),
      ),
    ]
    if (!autoStarted.current) {
      autoStarted.current = true
      start()
    }
    return () => offs.forEach((off) => off())
  }, [bridge, start])

  return { state, start, cancel }
}
