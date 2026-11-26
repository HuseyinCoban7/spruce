import { useCallback, useEffect, useRef, useState } from 'react'
import type { Bridge } from '../bridge'
import type { AppRow, LeftoverRow, LeftoversDone, UninstallOutcome } from '../screens/Apps/types'

export type UninstallStep = 'Uninstaller' | 'Verifying' | 'Scanning'

export type UninstallState =
  | { phase: 'idle' }
  | { phase: 'confirm'; app: AppRow }
  | { phase: 'running'; app: AppRow; sessionId: string; step: UninstallStep }
  | { phase: 'ended'; app: AppRow; sessionId: string; outcome: Exclude<UninstallOutcome, 'Removed'> }
  /** Removal verified, but the host's leftover list could not be read; retry with openPending. */
  | { phase: 'unreadable'; name: string; sessionId: string }
  | { phase: 'leftovers'; name: string; sessionId: string; items: LeftoverRow[]; budgetBytes: number | null; rebootPending: boolean }
  | { phase: 'cleaning'; name: string; sessionId: string; done: number; total: number; current: string }
  | { phase: 'result'; name: string; sessionId: string; result: LeftoversDone }

type LeftoversState = Extract<UninstallState, { phase: 'leftovers' }>

export interface UninstallApi {
  state: UninstallState
  /** Opens the confirm step. */
  begin(app: AppRow): void
  /** confirm → idle. */
  cancel(): void
  /** Starts the program's own uninstaller; rejects with the host's error (blocked, stale…) and stays in confirm. */
  start(acknowledgedProtected: boolean): Promise<void>
  stopWaiting(): Promise<void>
  /** Loads the leftovers of a session the host kept (an earlier run that was not finished). */
  openPending(sessionId: string, name: string): Promise<void>
  /** Sends the ticked rows; rejects with the host's error (clean_busy, stale…) and returns to the leftover list. */
  clean(ids: string[], personalConfirmed: boolean): Promise<void>
  /** Forgets the session on the host (the backups stay) and goes idle. */
  dismiss(): Promise<void>
  openBackupFolder(): Promise<void>
  /** Leaves the flow; a session the host still holds stays pending (the list shows it again). */
  close(): void
}

const IDLE: UninstallState = { phase: 'idle' }

/**
 * Owns the uninstall flow, like useClean owns a clean: it lives in App, so the flow survives switching screens.
 * Host events drive the state (a reply may arrive after the events it caused, R47), so every transition goes through
 * `stateRef`, which is always the latest state, also inside event handlers.
 */
export function useUninstall(bridge: Bridge): UninstallApi {
  const [state, setState] = useState<UninstallState>(IDLE)
  const stateRef = useRef<UninstallState>(IDLE)
  const set = useCallback((next: UninstallState) => {
    stateRef.current = next
    setState(next)
  }, [])
  // The list shown before a clean started: a rejected clean returns to it.
  const lastList = useRef<LeftoversState | null>(null)

  const loadLeftovers = useCallback(
    async (sessionId: string, name: string, rebootPending: boolean, stillWanted: (s: UninstallState) => boolean) => {
      const r = await bridge.call<{ items: LeftoverRow[]; budgetBytes: number | null }>('apps.leftovers', { sessionId })
      // The user may have moved to another flow while the host answered.
      if (!stillWanted(stateRef.current)) return
      const next: LeftoversState = { phase: 'leftovers', name, sessionId, items: r.items, budgetBytes: r.budgetBytes, rebootPending }
      lastList.current = next
      set(next)
    },
    [bridge, set],
  )

  useEffect(() => {
    // A session id is ours when it matches, or when the reply that carries it has not arrived yet ('').
    const mine = (s: UninstallState, id: string) => s.phase === 'running' && (s.sessionId === '' || s.sessionId === id)
    const offs = [
      bridge.onEvent('uninstall.step', (d: { sessionId: string; step: UninstallStep }) => {
        const s = stateRef.current
        if (s.phase === 'running' && mine(s, d.sessionId)) set({ ...s, sessionId: d.sessionId, step: d.step })
      }),
      bridge.onEvent('uninstall.done', (d: { sessionId: string; outcome: UninstallOutcome; rebootPending: boolean }) => {
        const s = stateRef.current
        if (s.phase !== 'running' || !mine(s, d.sessionId)) return
        if (d.outcome !== 'Removed') {
          set({ phase: 'ended', app: s.app, sessionId: d.sessionId, outcome: d.outcome })
          return
        }
        set({ ...s, sessionId: d.sessionId, step: 'Scanning' })
        const waiting = (x: UninstallState) => x.phase === 'running' && x.sessionId === d.sessionId
        loadLeftovers(d.sessionId, s.app.name, d.rebootPending, waiting).catch(() => {
          // The program is gone but its list could not be read: the host keeps the session (retry, or the list banner).
          if (waiting(stateRef.current)) set({ phase: 'unreadable', name: s.app.name, sessionId: d.sessionId })
        })
      }),
      bridge.onEvent('leftovers.progress', (d: { done: number; total: number; name: string }) => {
        const s = stateRef.current
        if (s.phase === 'cleaning') set({ ...s, done: d.done, total: d.total, current: d.name })
      }),
      bridge.onEvent('leftovers.done', (d: LeftoversDone) => {
        const s = stateRef.current
        if (s.phase === 'cleaning') set({ phase: 'result', name: s.name, sessionId: s.sessionId, result: d })
      }),
    ]
    return () => offs.forEach((off) => off())
  }, [bridge, set, loadLeftovers])

  const begin = useCallback((app: AppRow) => set({ phase: 'confirm', app }), [set])

  const cancel = useCallback(() => {
    if (stateRef.current.phase === 'confirm') set(IDLE)
  }, [set])

  const start = useCallback(
    async (acknowledgedProtected: boolean) => {
      const s = stateRef.current
      if (s.phase !== 'confirm') return
      // Running before the call, so events that beat the reply are not lost.
      set({ phase: 'running', app: s.app, sessionId: '', step: 'Uninstaller' })
      try {
        const r = await bridge.call<{ sessionId: string }>('apps.uninstall', { id: s.app.id, acknowledgedProtected })
        const now = stateRef.current
        if (now.phase === 'running' && now.sessionId === '') set({ ...now, sessionId: r.sessionId })
      } catch (e) {
        if (stateRef.current.phase === 'running') set(s)
        throw e
      }
    },
    [bridge, set],
  )

  const stopWaiting = useCallback(async () => {
    const s = stateRef.current
    if (s.phase === 'running' && s.sessionId) await bridge.call('apps.stopWaiting', { sessionId: s.sessionId })
  }, [bridge])

  const openPending = useCallback(
    (sessionId: string, name: string) => {
      const at = stateRef.current
      return loadLeftovers(sessionId, name, false, (s) => s === at)
    },
    [loadLeftovers],
  )

  const clean = useCallback(
    async (ids: string[], personalConfirmed: boolean) => {
      const s = stateRef.current
      if (s.phase !== 'leftovers' || ids.length === 0) return
      set({ phase: 'cleaning', name: s.name, sessionId: s.sessionId, done: 0, total: ids.length, current: '' })
      try {
        await bridge.call('apps.cleanLeftovers', { sessionId: s.sessionId, ids, personalConfirmed })
      } catch (e) {
        // leftovers.done may already have arrived (R47): the result stands, a late error reply is moot.
        if (stateRef.current.phase !== 'cleaning') return
        // The refusal usually means the list is outdated: show a fresh one (the old one if it cannot be read).
        await loadLeftovers(s.sessionId, s.name, s.rebootPending, (x) => x.phase === 'cleaning').catch(() => {})
        if (stateRef.current.phase === 'cleaning') set(lastList.current ?? s)
        throw e
      }
    },
    [bridge, set, loadLeftovers],
  )

  const dismiss = useCallback(async () => {
    const s = stateRef.current
    if ('sessionId' in s && s.sessionId) await bridge.call('apps.dismiss', { sessionId: s.sessionId })
    set(IDLE)
  }, [bridge, set])

  const openBackupFolder = useCallback(async () => {
    const s = stateRef.current
    if ('sessionId' in s && s.sessionId) await bridge.call('apps.openBackupFolder', { sessionId: s.sessionId })
  }, [bridge])

  const close = useCallback(() => {
    const p = stateRef.current.phase
    if (p === 'ended' || p === 'result' || p === 'leftovers' || p === 'unreadable') set(IDLE)
  }, [set])

  return { state, begin, cancel, start, stopWaiting, openPending, clean, dismiss, openBackupFolder, close }
}
