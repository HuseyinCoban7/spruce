import { useCallback, useEffect, useRef, useState } from 'react'
import type { Bridge } from '../bridge'
import type { CleanDone, CleanProgress } from '../screens/Suggestions/types'

export type CleanOutcome = { kind: 'done'; result: CleanDone; recycled: boolean } | { kind: 'failed'; message: string }

export type CleanState = { phase: 'idle' } | ({ phase: 'running' } & CleanProgress) | { phase: 'over'; outcome: CleanOutcome }

export interface CleanApi {
  state: CleanState
  /** True while suggestions.emptyRecycleBin runs: the host refuses scans and cleans meanwhile. */
  emptying: boolean
  /** Sends suggestions.clean; rejects with the host's error (stale, clean_busy…) and returns to idle. */
  start(ids: string[], personalConfirmed: boolean, recycled: boolean): Promise<void>
  /** Empties the Recycle Bin; resolves to the host's `emptied`. */
  emptyBin(): Promise<boolean>
  /** Clears a finished clean's result (before a new scan). */
  reset(): void
}

const IDLE: CleanState = { phase: 'idle' }

/**
 * Owns the app session's clean and bin-emptying operations, like useScan owns the scan: it lives in App,
 * so progress and the result survive switching screens.
 */
export function useClean(bridge: Bridge): CleanApi {
  const [state, setState] = useState<CleanState>(IDLE)
  const [emptying, setEmptying] = useState(false)
  // Whether the clean included leftovers / stale files (moved to the bin): picks the result wording.
  const recycled = useRef(true)

  useEffect(() => {
    const offs = [
      bridge.onEvent('clean.progress', (d: CleanProgress) => setState({ phase: 'running', ...d })),
      bridge.onEvent('clean.done', (d: CleanDone) =>
        setState({ phase: 'over', outcome: { kind: 'done', result: d, recycled: recycled.current } }),
      ),
      bridge.onEvent('clean.failed', (d: { message: string }) =>
        setState({ phase: 'over', outcome: { kind: 'failed', message: d.message } }),
      ),
      // A new scan's suggestions replace the last clean's result.
      bridge.onEvent('suggestions.ready', () => setState((s) => (s.phase === 'over' ? IDLE : s))),
    ]
    return () => offs.forEach((off) => off())
  }, [bridge])

  const start = useCallback(
    async (ids: string[], personalConfirmed: boolean, includesRecycled: boolean) => {
      if (ids.length === 0) return // the host rejects an empty list
      recycled.current = includesRecycled
      // Running before the call, so progress events that beat the reply are not lost.
      setState({ phase: 'running', done: 0, total: ids.length, name: '' })
      try {
        await bridge.call('suggestions.clean', { ids, personalConfirmed })
      } catch (e) {
        setState((s) => (s.phase === 'running' ? IDLE : s))
        throw e
      }
    },
    [bridge],
  )

  const emptyBin = useCallback(async () => {
    setEmptying(true)
    try {
      return (await bridge.call<{ emptied: boolean }>('suggestions.emptyRecycleBin')).emptied
    } finally {
      setEmptying(false)
    }
  }, [bridge])

  const reset = useCallback(() => setState((s) => (s.phase === 'over' ? IDLE : s)), [])

  return { state, emptying, start, emptyBin, reset }
}
