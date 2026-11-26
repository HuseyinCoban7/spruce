import { useCallback, useState } from 'react'
import type { AppRow } from '../screens/Apps/types'

export type UninstallState = { phase: 'idle' } | { phase: 'confirm'; app: AppRow }

export interface UninstallApi {
  state: UninstallState
  begin(app: AppRow): void
  cancel(): void
}

/** App-level uninstall flow; the confirm step opens here, the rest of the flow builds on it. */
export function useUninstall(): UninstallApi {
  const [state, setState] = useState<UninstallState>({ phase: 'idle' })
  const begin = useCallback((app: AppRow) => setState({ phase: 'confirm', app }), [])
  const cancel = useCallback(() => setState({ phase: 'idle' }), [])
  return { state, begin, cancel }
}
