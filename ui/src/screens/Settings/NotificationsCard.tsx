import { useEffect, useRef, useState, type JSX } from 'react'
import { BridgeError, type Bridge } from '../../bridge'
import { Segmented } from '../../components/Segmented'
import { tr } from '../../strings/tr'

interface NotifySettings {
  staleThresholdMonths: number
  notifyGrowth: boolean
  growthThresholdGb: number
  notifyLowSpace: boolean
  lowSpaceThresholdGb: number
  notifyUnusedApps: boolean
}

const GROWTH_OPTIONS = [5, 10, 20, 50].map((n) => ({ value: n, label: tr.notifications.gb(n) }))
const LOW_SPACE_OPTIONS = [25, 50, 100].map((n) => ({ value: n, label: tr.notifications.gb(n) }))
const errorText = (e: unknown) => (e instanceof BridgeError && tr.error[e.code]) || tr.error.internal

/** Settings card for the three scheduled-scan notifications, their thresholds and a test notification. */
export function NotificationsCard({ bridge, scheduleOn }: { bridge: Bridge; scheduleOn: boolean }): JSX.Element {
  const [s, setS] = useState<NotifySettings | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [testResult, setTestResult] = useState<boolean | null>(null)
  const current = useRef<NotifySettings | null>(null)
  const confirmed = useRef<NotifySettings | null>(null)
  const seq = useRef<Partial<Record<keyof NotifySettings, number>>>({})

  useEffect(() => {
    let live = true
    bridge.call<NotifySettings>('settings.get').then(
      (r) => {
        if (!live) return
        current.current = r
        confirmed.current = r
        setS(r)
      },
      (e) => live && setError(errorText(e)),
    )
    return () => {
      live = false
    }
  }, [bridge])

  /** Saves only the changed field. Per field, the newest request decides the error and rollback; a failure rolls back to the last value the host confirmed. */
  async function update(patch: Partial<NotifySettings>) {
    if (!current.current || !confirmed.current) return
    const key = Object.keys(patch)[0] as keyof NotifySettings
    const mine = (seq.current[key] = (seq.current[key] ?? 0) + 1)
    current.current = { ...current.current, ...patch }
    setS(current.current)
    setError(null)
    try {
      await bridge.call('settings.set', patch)
      confirmed.current = { ...confirmed.current, ...patch }
    } catch (e) {
      if (mine !== seq.current[key]) return // superseded: the newer request's result decides
      current.current = { ...current.current!, [key]: confirmed.current[key] }
      setS(current.current)
      setError(errorText(e))
    }
  }

  async function sendTest() {
    setTestResult(null)
    setError(null)
    try {
      const r = await bridge.call<{ shown: boolean }>('notifications.test')
      setTestResult(r.shown)
    } catch (e) {
      setError(errorText(e))
    }
  }

  const off = s === null

  function row(
    name: string,
    on: boolean | undefined,
    field: 'notifyGrowth' | 'notifyLowSpace' | 'notifyUnusedApps',
    below: JSX.Element,
  ) {
    return (
      <div className="notify-row">
        <div className="notify-head">
          <span>{name}</span>
          <button
            type="button"
            role="switch"
            className="switch"
            aria-label={name}
            aria-checked={on ?? false}
            disabled={off}
            onClick={() => void update({ [field]: !on })}
          />
        </div>
        {below}
      </div>
    )
  }

  return (
    <section className={`panel${scheduleOn ? '' : ' dim'}`} aria-labelledby="settings-notifications">
      <h2 id="settings-notifications" className="panel-title">
        {tr.notifications.title}
      </h2>
      {!scheduleOn && <p className="muted">{tr.notifications.needsSchedule}</p>}
      {row(
        tr.notifications.growth,
        s?.notifyGrowth,
        'notifyGrowth',
        <Segmented
          label={tr.notifications.growth}
          options={GROWTH_OPTIONS}
          value={s?.growthThresholdGb ?? null}
          onChange={(v) => void update({ growthThresholdGb: v })}
          disabled={off}
        />,
      )}
      {row(
        tr.notifications.lowSpace,
        s?.notifyLowSpace,
        'notifyLowSpace',
        <Segmented
          label={tr.notifications.lowSpace}
          options={LOW_SPACE_OPTIONS}
          value={s?.lowSpaceThresholdGb ?? null}
          onChange={(v) => void update({ lowSpaceThresholdGb: v })}
          disabled={off}
        />,
      )}
      {row(
        tr.notifications.unusedApps,
        s?.notifyUnusedApps,
        'notifyUnusedApps',
        <p className="muted">{s ? tr.notifications.unusedThreshold(s.staleThresholdMonths) : ''}</p>,
      )}
      <div className="seg-row">
        <button type="button" onClick={() => void sendTest()}>
          {tr.notifications.test}
        </button>
        <span className="saved" role="status">
          {testResult === null ? '' : testResult ? tr.notifications.testShown : tr.notifications.testNotShown}
        </span>
      </div>
      {error && (
        <p className="field-error" role="alert">
          {error}
        </p>
      )}
    </section>
  )
}
