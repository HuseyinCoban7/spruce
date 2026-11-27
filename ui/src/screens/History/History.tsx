import { useCallback, useEffect, useRef, useState, type KeyboardEvent } from 'react'
import { bridge as defaultBridge, BridgeError, type Bridge } from '../../bridge'
import { formatBytes } from '../../format'
import { tr } from '../../strings/tr'
import { GrowthList } from './GrowthList'
import type { HistoryView, Period } from './types'
import { UsageChart } from './UsageChart'

const PERIODS: Period[] = ['1m', '3m', '1y', 'all']
const GB = 1024 ** 3

const errorText = (e: unknown) => (e instanceof BridgeError && tr.error[e.code]) || tr.error.internal

/** Disk usage over time (one point per scan), headline numbers and the folders that grew the most. */
export function History({ bridge = defaultBridge, onOpenFolder }: { bridge?: Bridge; onOpenFolder(path: string): void }) {
  const [period, setPeriod] = useState<Period>('3m')
  const [view, setView] = useState<HistoryView | null>(null)
  const [error, setError] = useState<string | null>(null)
  const periodRef = useRef(period)
  // Load ticket: only the newest request may commit its result.
  const latest = useRef(0)
  const radios = useRef<Array<HTMLButtonElement | null>>([])

  const load = useCallback(
    async (p: Period) => {
      const ticket = ++latest.current
      try {
        const v = await bridge.call<HistoryView>('history.get', { period: p })
        if (ticket !== latest.current) return
        setView(v)
        setError(null)
      } catch (e) {
        if (ticket === latest.current) setError(errorText(e))
      }
    },
    [bridge],
  )

  useEffect(() => {
    periodRef.current = period
    // Fetching from the host is the external sync.
    // oxlint-disable-next-line react/set-state-in-effect
    void load(period)
  }, [period, load])

  useEffect(() => {
    return bridge.onEvent('history.updated', () => void load(periodRef.current))
  }, [bridge, load])

  function onKeyDown(e: KeyboardEvent, index: number) {
    const step = e.key === 'ArrowRight' || e.key === 'ArrowDown' ? 1 : e.key === 'ArrowLeft' || e.key === 'ArrowUp' ? -1 : 0
    if (!step) return
    e.preventDefault()
    const next = (index + step + PERIODS.length) % PERIODS.length
    radios.current[next]?.focus()
    setPeriod(PERIODS[next])
  }

  const change = view?.changeBytes ?? null
  const changeClass = change === null || change === 0 ? '' : change > 0 ? 'grow' : 'shrink'
  const changeText = change === null ? '—' : (change > 0 ? '+' : change < 0 ? '−' : '') + formatBytes(Math.abs(change))

  return (
    <main className="screen history">
      <div className="hist-head">
        <h1>{tr.history.heading}</h1>
        <div className="segmented" role="radiogroup" aria-label={tr.history.periodLabel}>
          {PERIODS.map((p, i) => (
            <button
              key={p}
              ref={(el) => {
                radios.current[i] = el
              }}
              type="button"
              role="radio"
              aria-checked={period === p}
              tabIndex={period === p ? 0 : -1}
              onClick={() => setPeriod(p)}
              onKeyDown={(e) => onKeyDown(e, i)}
            >
              {tr.history.periods[p]}
            </button>
          ))}
        </div>
      </div>

      {error && (
        <div className="toast error" role="alert">
          <span>{error}</span>
          <button type="button" className="link" aria-label={tr.toast.dismiss} onClick={() => setError(null)}>
            ✕
          </button>
        </div>
      )}

      {!view ? (
        !error && <p className="muted">{tr.diskMap.loading}</p>
      ) : view.points.length === 0 ? (
        <section className="panel map-empty">
          {/* usedBytes comes from the newest record overall: set means older records exist outside this period. */}
          <p>{view.usedBytes === null ? tr.history.empty : tr.history.emptyPeriod}</p>
        </section>
      ) : (
        <>
          <div className="hist-cards">
            <div className="hist-card">
              <span className="hist-label">{tr.history.used}</span>
              <span className="hist-value">{view.usedBytes === null ? '—' : formatBytes(view.usedBytes)}</span>
            </div>
            <div className="hist-card">
              <span className="hist-label">{tr.history.change(period)}</span>
              <span className={`hist-value ${changeClass}`}>{changeText}</span>
            </div>
            <div className="hist-card">
              <span className="hist-label">{tr.history.free}</span>
              <span className="hist-value">{view.freeBytes === null ? '—' : formatBytes(view.freeBytes)}</span>
              <span className="hist-sub">{tr.history.threshold(Math.round(view.lowSpaceThresholdBytes / GB))}</span>
            </div>
          </div>

          <section className="panel" aria-labelledby="hist-chart">
            <h2 id="hist-chart" className="panel-title">
              {tr.history.chartTitle} <span className="hist-hint">· {tr.history.chartHint}</span>
            </h2>
            <UsageChart points={view.points} thresholdBytes={view.lowSpaceThresholdBytes} />
          </section>

          <section className="panel" aria-labelledby="hist-growth">
            <h2 id="hist-growth" className="panel-title">
              {tr.history.growthTitle}
            </h2>
            {view.note === 'Single' ? (
              <p className="muted">{tr.history.single}</p>
            ) : view.note === 'NoComparable' ? (
              <p className="muted">{tr.history.noComparable}</p>
            ) : view.growth.length === 0 ? (
              <p className="muted">{tr.history.noGrowth}</p>
            ) : (
              <GrowthList
                rows={view.growth}
                fromUtc={view.growthFromUtc}
                toUtc={view.growthToUtc}
                onOpen={onOpenFolder}
              />
            )}
          </section>
        </>
      )}
    </main>
  )
}
