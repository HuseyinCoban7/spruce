import { useCallback, useEffect, useRef, useState } from 'react'
import { bridge as defaultBridge, type Bridge } from '../../bridge'
import { Card } from '../../components/Card'
import { EmptyState } from '../../components/EmptyState'
import { PageHeader } from '../../components/PageHeader'
import { Segmented } from '../../components/Segmented'
import { Skeleton } from '../../components/Skeleton'
import { errorText } from '../../errorText'
import { formatBytes } from '../../format'
import { CloseIcon } from '../../shell/icons'
import { tr } from '../../strings/tr'
import { GrowthList } from './GrowthList'
import type { HistoryView, Period } from './types'
import { UsageChart } from './UsageChart'

const PERIODS = (['1m', '3m', '1y', 'all'] as const).map((value) => ({ value, label: tr.history.periods[value] }))
const GB = 1024 ** 3

/** Disk usage over time (one point per scan), headline numbers and the folders that grew the most. */
export function History({ bridge = defaultBridge, onOpenFolder }: { bridge?: Bridge; onOpenFolder(path: string): void }) {
  const [period, setPeriod] = useState<Period>('3m')
  const [view, setView] = useState<HistoryView | null>(null)
  const [error, setError] = useState<string | null>(null)
  const periodRef = useRef(period)
  // Load ticket: only the newest request may commit its result.
  const latest = useRef(0)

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

  const change = view?.changeBytes ?? null
  const changeClass = change === null || change === 0 ? '' : change > 0 ? 'grow' : 'shrink'
  const changeText = change === null ? '—' : (change > 0 ? '+' : change < 0 ? '−' : '') + formatBytes(Math.abs(change))

  return (
    <main className="screen history">
      <PageHeader
        title={tr.history.heading}
        actions={<Segmented label={tr.history.periodLabel} options={PERIODS} value={period} onChange={(p) => setPeriod(p)} />}
      />

      {error && (
        <div className="toast error" role="alert">
          <span>{error}</span>
          <button type="button" className="icon-btn" aria-label={tr.toast.dismiss} onClick={() => setError(null)}>
            <CloseIcon />
          </button>
        </div>
      )}

      {!view ? (
        !error && <Skeleton rows={4} />
      ) : view.points.length === 0 ? (
        // usedBytes comes from the newest record overall: set means older records exist outside this period.
        <EmptyState title={view.usedBytes === null ? tr.history.empty : tr.history.emptyPeriod} />
      ) : (
        <>
          <div className="hist-cards">
            <Card className="hist-card">
              <span className="hist-label">{tr.history.used}</span>
              <span className="hist-value">{view.usedBytes === null ? '—' : formatBytes(view.usedBytes)}</span>
            </Card>
            <Card className="hist-card">
              <span className="hist-label">{tr.history.change(period)}</span>
              <span className={`hist-value ${changeClass}`}>{changeText}</span>
            </Card>
            <Card className="hist-card">
              <span className="hist-label">{tr.history.free}</span>
              <span className="hist-value">{view.freeBytes === null ? '—' : formatBytes(view.freeBytes)}</span>
              <span className="hist-sub">{tr.history.threshold(Math.round(view.lowSpaceThresholdBytes / GB))}</span>
            </Card>
          </div>

          <Card
            title={
              <>
                {tr.history.chartTitle} <span className="hist-hint">· {tr.history.chartHint}</span>
              </>
            }
            aria-label={tr.history.chartTitle}
          >
            <UsageChart points={view.points} thresholdBytes={view.lowSpaceThresholdBytes} />
          </Card>

          <Card title={tr.history.growthTitle} aria-label={tr.history.growthTitle}>
            {view.note === 'Single' ? (
              <EmptyState title={tr.history.single} />
            ) : view.note === 'NoComparable' ? (
              <EmptyState title={tr.history.noComparable} />
            ) : view.growth.length === 0 ? (
              <EmptyState title={tr.history.noGrowth} />
            ) : (
              <GrowthList
                rows={view.growth}
                fromUtc={view.growthFromUtc}
                toUtc={view.growthToUtc}
                onOpen={onOpenFolder}
              />
            )}
          </Card>
        </>
      )}
    </main>
  )
}
