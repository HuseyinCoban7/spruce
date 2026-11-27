import { useEffect, useRef, useState, type JSX } from 'react'
import { BridgeError, type Bridge } from '../../bridge'
import { Segmented } from '../../components/Segmented'
import { tr } from '../../strings/tr'

type Frequency = 'Daily' | 'Weekly' | 'Monthly' | 'Off'
interface ScheduleReply {
  state: 'Registered' | 'Absent' | 'Unknown'
  frequency: Frequency | null
  lastRunUtc: string | null
  pathMismatch: boolean
  otherAccount: boolean
}

const OPTIONS = (['Daily', 'Weekly', 'Monthly', 'Off'] as const).map((value) => ({ value, label: tr.schedule.frequency[value] }))
const errorText = (e: unknown) => (e instanceof BridgeError && tr.error[e.code]) || tr.error.internal

interface Props {
  bridge: Bridge
  /** Reports whether a scan schedule is active (read, and after each change). */
  onChange?(on: boolean): void
}

/** Settings card for the scheduled silent scan: frequency, last run, and repair of a stale task path. */
export function ScheduleCard({ bridge, onChange }: Props): JSX.Element {
  const [info, setInfo] = useState<ScheduleReply | null>(null)
  const [failed, setFailed] = useState(false)
  const [freq, setFreq] = useState<Frequency | null>(null)
  const [error, setError] = useState<string | null>(null)
  const confirmed = useRef<Frequency | null>(null)
  const requestId = useRef(0)
  const onChangeRef = useRef(onChange)
  useEffect(() => {
    onChangeRef.current = onChange
  })

  useEffect(() => {
    let live = true
    bridge.call<ScheduleReply>('schedule.get').then(
      (r) => {
        if (!live) return
        const f: Frequency | null = r.state === 'Registered' ? (r.frequency ?? 'Off') : r.state === 'Absent' ? 'Off' : null
        setInfo(r)
        setFreq(f)
        confirmed.current = f
        onChangeRef.current?.(f !== null && f !== 'Off')
      },
      () => live && setFailed(true),
    )
    return () => {
      live = false
    }
  }, [bridge])

  async function choose(value: Frequency, repair = false) {
    if (value === freq && !repair) return
    const mine = ++requestId.current
    setFreq(value)
    setError(null)
    try {
      await bridge.call('schedule.set', { frequency: value })
      if (mine !== requestId.current) return
      confirmed.current = value
      if (repair) setInfo((i) => (i ? { ...i, pathMismatch: false } : i))
      onChangeRef.current?.(value !== 'Off')
    } catch (e) {
      if (mine !== requestId.current) return
      setFreq(confirmed.current)
      setError(errorText(e))
    }
  }

  const unknown = failed || info?.state === 'Unknown'
  const locked = info === null || unknown || info.otherAccount

  return (
    <section className="panel" aria-labelledby="settings-schedule">
      <h2 id="settings-schedule" className="panel-title">
        {tr.schedule.cardTitle}
      </h2>
      <div className="seg-row">
        <Segmented label={tr.schedule.cardTitle} options={OPTIONS} value={freq} onChange={(v) => void choose(v)} disabled={locked} />
      </div>
      {unknown && <p className="muted">{tr.schedule.unknown}</p>}
      {info?.otherAccount && <p className="muted">{tr.error.other_account}</p>}
      {info && !unknown && (
        <p className="muted">{info.lastRunUtc ? tr.schedule.lastRun(info.lastRunUtc) : tr.schedule.neverRan}</p>
      )}
      {info?.pathMismatch && !info.otherAccount && (
        <p className="note warn">
          <span>{tr.schedule.mismatch}</span>
          <button type="button" className="link" onClick={() => void choose(freq ?? 'Off', true)} disabled={freq === null}>
            {tr.schedule.repair}
          </button>
        </p>
      )}
      {error && (
        <p className="field-error" role="alert">
          {error}
        </p>
      )}
    </section>
  )
}
