import { useCallback, useEffect, useRef, useState, type KeyboardEvent } from 'react'
import { bridge as defaultBridge, BridgeError, type Bridge } from '../../bridge'
import { tr } from '../../strings/tr'
import { NotificationsCard } from './NotificationsCard'
import { ScheduleCard } from './ScheduleCard'

const OPTIONS = [3, 6, 12, 24] as const

function errorText(e: unknown): string {
  return (e instanceof BridgeError && tr.error[e.code]) || tr.error.internal
}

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
  const radios = useRef<Array<HTMLButtonElement | null>>([])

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

  function onKeyDown(e: KeyboardEvent, index: number) {
    const step = e.key === 'ArrowRight' || e.key === 'ArrowDown' ? 1 : e.key === 'ArrowLeft' || e.key === 'ArrowUp' ? -1 : 0
    if (!step) return
    e.preventDefault()
    const next = (index + step + OPTIONS.length) % OPTIONS.length
    radios.current[next]?.focus()
    void choose(OPTIONS[next])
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

  // Roving tabindex: the checked option is the tab stop (first one when nothing is loaded yet).
  const tabStop = OPTIONS.findIndex((o) => o === months)

  return (
    <main className="screen settings">
      <h1>{tr.settings.heading}</h1>

      {error && (
        <div className="toast error" role="alert">
          <span>{error}</span>
        </div>
      )}

      <section className="panel" aria-labelledby="settings-stale">
        <h2 id="settings-stale" className="panel-title">
          {tr.settings.staleTitle}
        </h2>
        <p className="muted">{tr.settings.staleHint}</p>
        <div className="seg-row">
          <div className="segmented" role="radiogroup" aria-label={tr.settings.staleTitle}>
            {OPTIONS.map((o, i) => (
              <button
                key={o}
                ref={(el) => {
                  radios.current[i] = el
                }}
                type="button"
                role="radio"
                aria-checked={months === o}
                tabIndex={i === (tabStop < 0 ? 0 : tabStop) ? 0 : -1}
                disabled={months === null}
                onClick={() => void choose(o)}
                onKeyDown={(e) => onKeyDown(e, i)}
              >
                {tr.settings.months(o)}
              </button>
            ))}
          </div>
          <span className="saved" role="status">
            {saved ? tr.settings.saved : ''}
          </span>
        </div>
      </section>

      <ScheduleCard bridge={bridge} onChange={setScheduleOn} />
      <NotificationsCard bridge={bridge} scheduleOn={scheduleOn} />

      <section className="panel" aria-labelledby="settings-protection">
        <h2 id="settings-protection" className="panel-title">
          {tr.settings.protectionTitle}
        </h2>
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
      </section>
    </main>
  )
}
