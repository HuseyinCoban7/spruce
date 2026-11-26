import { useEffect, useState } from 'react'
import { bridge as defaultBridge, BridgeError, type Bridge } from './bridge'
import { Apps } from './screens/Apps/Apps'
import DiskMap from './screens/DiskMap/DiskMap'
import type { AppInfo } from './types'
import Settings from './screens/Settings/Settings'
import { Suggestions } from './screens/Suggestions/Suggestions'
import { Sidebar, type Screen } from './shell/Sidebar'
import { useClean } from './shell/useClean'
import { useScan } from './shell/useScan'
import { useUninstall } from './shell/useUninstall'
import { tr } from './strings/tr'

const errorText = (e: unknown) => (e instanceof BridgeError && tr.error[e.code]) || tr.error.internal

export default function App({ bridge = defaultBridge }: { bridge?: Bridge }) {
  const [screen, setScreen] = useState<Screen>('suggestions')
  const [info, setInfo] = useState<AppInfo | null>(null)
  const [error, setError] = useState<string | null>(null)
  const scan = useScan(bridge)
  // App-level, like the scan: a clean's progress and result survive switching screens.
  const clean = useClean(bridge)
  const uninstall = useUninstall(bridge)
  // Counts finished scans, so the app list reloads (sizes become measured) after each one.
  const [scanDoneCount, setScanDoneCount] = useState(0)
  const [lastPhase, setLastPhase] = useState(scan.state.phase)
  if (scan.state.phase !== lastPhase) {
    setLastPhase(scan.state.phase)
    if (scan.state.phase === 'done') setScanDoneCount((n) => n + 1)
  }

  useEffect(() => {
    let live = true
    bridge.call<AppInfo>('app.info').then(
      (i) => live && setInfo(i),
      (e) => live && setError(errorText(e)),
    )
    return () => {
      live = false
    }
  }, [bridge])

  function elevate() {
    bridge.call('app.restartElevated').catch((e) => setError(errorText(e)))
  }

  return (
    <div className="shell">
      <Sidebar screen={screen} onNavigate={setScreen} info={info} onElevate={elevate} />
      <div className="content">
        {error && (
          <div className="toast error" role="alert">
            <span>{error}</span>
            <button type="button" className="link" aria-label={tr.toast.dismiss} onClick={() => setError(null)}>
              ✕
            </button>
          </div>
        )}
        {screen === 'suggestions' && <Suggestions bridge={bridge} scan={scan.state} clean={clean} onRescan={scan.start} />}
        {screen === 'diskmap' && <DiskMap bridge={bridge} scan={scan.state} />}
        {screen === 'apps' && <Apps bridge={bridge} uninstall={uninstall} onElevate={elevate} scanDoneCount={scanDoneCount} />}
        {screen === 'settings' && <Settings bridge={bridge} />}
      </div>
    </div>
  )
}
