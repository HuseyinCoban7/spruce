import { useCallback, useEffect, useRef, useState } from 'react'
import { bridge as defaultBridge, type Bridge } from '../../bridge'
import { Card } from '../../components/Card'
import { PageHeader } from '../../components/PageHeader'
import { Segmented } from '../../components/Segmented'
import { errorText } from '../../errorText'
import { tr } from '../../strings/tr'
import { NotificationsCard } from './NotificationsCard'
import { ScheduleCard } from './ScheduleCard'

const OPTIONS = [3, 6, 12, 24].map((value) => ({ value, label: tr.settings.months(value) }))

/** Settings: stale-file threshold (segmented radio group) and the user's protection list. */
export default function Settings({ bridge = defaultBridge }: { bridge?: Bridge }) {
  const [months, setMonths] = useState<number | null>(null)
  const [paths, setPaths] = useState<string[] | null>(null)
  const [saved, setSaved] = useState(false)
  const [scheduleOn, setScheduleOn] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const savedTimer = useRef<number | undefined>(undefined)
  // Last value the backend accepted, and a counter so only the newest save may touch state.
  const confirmed = useRef<number | null>(null)
  const requestId = useRef(0)

  const loadPaths = useCallback(() => {
    return bridge.call<{ paths: string[] }>('protection.list').then(
      (r) => setPaths(r.paths),
      (e) => setError(errorText(e)),
    )
  }, [bridge])

  useEffect(() => {
    let live = true
    bridge.call<{ staleThresholdMonths: number }>('settings.get').then(
      (r) => {
        if (!live) return
        confirmed.current = r.staleThresholdMonths
        setMonths(r.staleThresholdMonths)
      },
      (e) => live && setError(errorText(e)),
    )
    bridge.call<{ paths: string[] }>('protection.list').then(
      (r) => live && setPaths(r.paths),
      (e) => live && setError(errorText(e)),
    )
    return () => {
      live = false
      window.clearTimeout(savedTimer.current)
    }
  }, [bridge])

  async function choose(value: number) {
    if (value === months) return
    const mine = ++requestId.current
    setMonths(value)
    setError(null)
    setSaved(false)
    try {
      await bridge.call('settings.set', { staleThresholdMonths: value })
      if (mine !== requestId.current) return
      confirmed.current = value
      setSaved(true)
      window.clearTimeout(savedTimer.current)
      savedTimer.current = window.setTimeout(() => setSaved(false), 2000)
    } catch (e) {
      if (mine !== requestId.current) return // superseded by a newer choice: its result decides
      setMonths(confirmed.current)
      setError(errorText(e))
    }
  }

  async function remove(path: string) {
    setError(null)
    try {
      await bridge.call('protection.remove', { path })
      await loadPaths()
    } catch (e) {
      setError(errorText(e))
    }
  }

  return (
    <main className="screen settings">
      <PageHeader title={tr.settings.heading} />

      {error && (
        <div className="toast error" role="alert">
          <span>{error}</span>
        </div>
      )}

      <Card title={tr.settings.staleTitle} aria-label={tr.settings.staleTitle}>
        <p className="muted">{tr.settings.staleHint}</p>
        <div className="seg-row">
          <Segmented label={tr.settings.staleTitle} options={OPTIONS} value={months} onChange={(v) => void choose(v)} disabled={months === null} />
          <span className="saved" role="status">
            {saved ? tr.settings.saved : ''}
          </span>
        </div>
      </Card>

      <ScheduleCard bridge={bridge} onChange={setScheduleOn} />
      <NotificationsCard bridge={bridge} scheduleOn={scheduleOn} />

      <Card title={tr.settings.protectionTitle} aria-label={tr.settings.protectionTitle}>
        {paths === null ? (
          <p className="muted">{tr.settings.loading}</p>
        ) : paths.length === 0 ? (
          <p className="muted">{tr.settings.protectionEmpty}</p>
        ) : (
          <ul className="prot-list">
            {paths.map((p) => (
              <li key={p} className="prot-row">
                <span className="prot-path" title={p}>
                  {p}
                </span>
                <button type="button" aria-label={tr.settings.remove(p)} onClick={() => void remove(p)}>
                  {tr.settings.removeLabel}
                </button>
              </li>
            ))}
          </ul>
        )}
      </Card>
    </main>
  )
}
