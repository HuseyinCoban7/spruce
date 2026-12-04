import { useEffect, useState } from 'react'
import { bridge as defaultBridge, BridgeError, type Bridge } from './bridge'
import { elevateBlockedText } from './components/elevateBlocked'
import { Apps } from './screens/Apps/Apps'
import { History } from './screens/History/History'
import DiskMap from './screens/DiskMap/DiskMap'
import type { AppInfo } from './types'
import type { Filter } from './screens/Apps/types'
import Settings from './screens/Settings/Settings'
import { Suggestions } from './screens/Suggestions/Suggestions'
import { Sidebar, type Screen } from './shell/Sidebar'
import { useClean } from './shell/useClean'
import { useScan } from './shell/useScan'
import { useUninstall } from './shell/useUninstall'
import { tr } from './strings/tr'

const prefersReducedMotion = () => window.matchMedia?.('(prefers-reduced-motion: reduce)').matches ?? false

const errorText = (e: unknown) => (e instanceof BridgeError && tr.error[e.code]) || tr.error.internal

export default function App({ bridge = defaultBridge }: { bridge?: Bridge }) {
  const [screen, setScreen] = useState<Screen>('suggestions')
  // Folder the history screen asked the disk map to open; cleared once the map has used it.
  const [diskMapPath, setDiskMapPath] = useState<string | null>(null)
  const [info, setInfo] = useState<AppInfo | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  // Filter the Apps screen opens with after a notification click; the key remounts it for each such navigation.
  const [appsFilter, setAppsFilter] = useState<Filter | undefined>(undefined)
  const [appsKey, setAppsKey] = useState(0)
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
      (i) => {
        if (!live) return
        setInfo(i)
        openNamedScreen(i.startScreen)
        if (i.historyReset) setNotice(tr.history.resetNotice)
      },
      (e) => live && setError(errorText(e)),
    )
    return () => {
      live = false
    }
  }, [bridge])

  useEffect(() => bridge.onEvent('app.navigate', (d) => openNamedScreen((d as { screen?: string | null } | null)?.screen)), [bridge])

  function openNamedScreen(name: string | null | undefined) {
    if (name === 'gecmis') {
      setAppsFilter(undefined)
      setScreen('history')
    } else if (name === 'uygulamalar') {
      setAppsFilter('unused')
      setAppsKey((k) => k + 1)
      setScreen('apps')
    }
  }

  function navigate(next: Screen) {
    setAppsFilter(undefined)
    setScreen(next)
  }

  function openFolderInDiskMap(path: string) {
    setDiskMapPath(path)
    setScreen('diskmap')
  }

  // R34: the reason shown next to every elevate button. While app.info is unknown (or failed) the buttons work and the
  // host refuses if it must.
  const elevateBlocked = elevateBlockedText(info)

  function elevate() {
    bridge.call('app.restartElevated').catch((e) => {
      setError(errorText(e))
      // Refused for a reason the buttons can show (set since app.info answered, or app.info never answered): show it.
      if (e instanceof BridgeError && (e.code === 'elevate_unsafe_environment' || e.code === 'elevate_unavailable'))
        bridge.call<AppInfo>('app.info').then(setInfo, () => {})
    })
  }

  return (
    <div className="shell">
      <Sidebar screen={screen} onNavigate={navigate} info={info} onElevate={elevate} />
      <div className="content">
        {error && (
          <div className="toast error" role="alert">
            <span>{error}</span>
            <button type="button" className="link" aria-label={tr.toast.dismiss} onClick={() => setError(null)}>
              ✕
            </button>
          </div>
        )}
        {notice && (
          <div className="toast info" role="status">
            <span>{notice}</span>
            <button type="button" className="link" aria-label={tr.toast.dismiss} onClick={() => setNotice(null)}>
              ✕
            </button>
          </div>
        )}
        <div key={screen} className={prefersReducedMotion() ? undefined : 'screen-enter'}>
        {screen === 'suggestions' && <Suggestions bridge={bridge} scan={scan.state} clean={clean} elevateBlocked={elevateBlocked} onRescan={scan.start} />}
        {screen === 'diskmap' && (
          <DiskMap
            bridge={bridge}
            scan={scan.state}
            initialPath={diskMapPath}
            onInitialPathUsed={() => setDiskMapPath(null)}
          />
        )}
        {screen === 'apps' && <Apps key={appsKey} bridge={bridge} uninstall={uninstall} elevateBlocked={elevateBlocked} onElevate={elevate} scanDoneCount={scanDoneCount} initialFilter={appsFilter} />}
        {screen === 'history' && <History bridge={bridge} onOpenFolder={openFolderInDiskMap} />}
        {screen === 'settings' && <Settings bridge={bridge} />}
        </div>
      </div>
    </div>
  )
}
