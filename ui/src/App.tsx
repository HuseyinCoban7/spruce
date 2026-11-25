import { useEffect, useState } from 'react'
import { bridge as defaultBridge, BridgeError, type Bridge } from './bridge'
import DiskMap from './screens/DiskMap/DiskMap'
import type { AppInfo } from './types'
import { Suggestions } from './screens/Suggestions/Suggestions'
import { Sidebar, type Screen } from './shell/Sidebar'
import { useScan } from './shell/useScan'
import { tr } from './strings/tr'

const errorText = (e: unknown) => (e instanceof BridgeError && tr.error[e.code]) || tr.error.internal

export default function App({ bridge = defaultBridge }: { bridge?: Bridge }) {
  const [screen, setScreen] = useState<Screen>('suggestions')
  const [info, setInfo] = useState<AppInfo | null>(null)
  const [error, setError] = useState<string | null>(null)
  const scan = useScan(bridge)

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
        {screen === 'suggestions' && <Suggestions scan={scan.state} onRetry={scan.start} />}
        {screen === 'diskmap' && <DiskMap bridge={bridge} scan={scan.state} />}
        {screen === 'settings' && (
          <main className="screen">
            <h1>{tr.settings.heading}</h1>
          </main>
        )}
      </div>
    </div>
  )
}
