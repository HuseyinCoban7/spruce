import { useEffect, useRef, useState, type JSX } from 'react'
import { BridgeError, type Bridge } from '../../bridge'
import { tr } from '../../strings/tr'

interface ScheduleReply {
  offerVisible: boolean
}

const errorText = (e: unknown) => (e instanceof BridgeError && tr.error[e.code]) || tr.error.internal

/** One-time card offering the weekly silent scan; hides itself once accepted or dismissed. */
export function ScheduleOffer({ bridge }: { bridge: Bridge }): JSX.Element | null {
  const [visible, setVisible] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [confirmed, setConfirmed] = useState(false)
  const timer = useRef<number | undefined>(undefined)

  useEffect(() => {
    let live = true
    bridge.call<ScheduleReply>('schedule.get').then(
      (r) => live && setVisible(r.offerVisible),
      () => {}, // no card when the state cannot be read
    )
    return () => {
      live = false
      window.clearTimeout(timer.current)
    }
  }, [bridge])

  async function enable() {
    setBusy(true)
    setError(null)
    try {
      await bridge.call('schedule.set', { frequency: 'Weekly' })
      setVisible(false)
      setConfirmed(true)
      timer.current = window.setTimeout(() => setConfirmed(false), 5000)
    } catch (e) {
      setError(errorText(e))
    } finally {
      setBusy(false)
    }
  }

  async function dismiss() {
    setBusy(true)
    setError(null)
    try {
      await bridge.call('schedule.dismissOffer')
      setVisible(false)
    } catch (e) {
      setError(errorText(e))
    } finally {
      setBusy(false)
    }
  }

  return (
    <>
      {visible && (
        <section className="panel offer" aria-labelledby="schedule-offer-title">
          <h2 id="schedule-offer-title" className="offer-title">
            {tr.schedule.offerTitle}
          </h2>
          <p className="muted">{tr.schedule.offerBody}</p>
          {error && (
            <p className="field-error" role="alert">
              {error}
            </p>
          )}
          <div className="offer-actions">
            <button type="button" className="primary" disabled={busy} onClick={() => void enable()}>
              {tr.schedule.enable}
            </button>
            <button type="button" disabled={busy} onClick={() => void dismiss()}>
              {tr.schedule.notNow}
            </button>
          </div>
        </section>
      )}
      {confirmed && (
        <p className="saved" role="status">
          {tr.schedule.enabled}
        </p>
      )}
    </>
  )
}
