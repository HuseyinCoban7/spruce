import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { Card } from '../../components/Card'
import { EmptyState } from '../../components/EmptyState'
import { PageHeader } from '../../components/PageHeader'
import { Skeleton } from '../../components/Skeleton'
import { bridge as defaultBridge, BridgeError, type Bridge } from '../../bridge'
import type { UninstallApi } from '../../shell/useUninstall'
import { tr } from '../../strings/tr'
import { AppList } from './AppList'
import { AppPanel } from './AppPanel'
import { UninstallFlow } from './UninstallFlow'
import { isUnused, knownSize, sortApps, type AppsListResult, type Filter, type SortKey } from './types'

const DEFAULT_MONTHS = 6
const NO_ICONS: Record<string, string> = {}
const NEVER = new Date(0) // placeholder before the first load, when there is nothing to age
const SORTS: SortKey[] = ['size', 'lastUsed', 'installed']
const FILTERS: Filter[] = ['all', 'unused', 'store']

const errorText = (e: unknown) => (e instanceof BridgeError && tr.error[e.code]) || tr.error.internal

interface Loaded {
  result: AppsListResult
  months: number
  now: Date
}

/** Uygulamalar: installed programs with search, sort and filter, and a detail panel on the right. */
export function Apps(props: {
  bridge?: Bridge
  uninstall: UninstallApi
  /** False outside Program Files: restart-as-administrator buttons are disabled with the reason (F1). */
  elevateBlocked: string | null
  onElevate(): void
  scanDoneCount: number
  initialFilter?: Filter
}) {
  const { bridge = defaultBridge, uninstall, elevateBlocked, onElevate, scanDoneCount, initialFilter } = props
  const [loaded, setLoaded] = useState<Loaded | null>(null)
  // Icons come after the list, tagged with the list generation they belong to.
  const [icons, setIcons] = useState<{
    generation: number
    byId: Record<string, string>
  } | null>(null)
  const [failed, setFailed] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [query, setQuery] = useState('')
  const [sort, setSort] = useState<SortKey>('size')
  const [filter, setFilter] = useState<Filter>(initialFilter ?? 'all')
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const listBox = useRef<HTMLDivElement>(null)
  // Bumped to reload the list (retry, or a stale answer from the host); the effect below does the fetch.
  const [reloadKey, setReloadKey] = useState(0)
  const reload = useCallback(() => setReloadKey((k) => k + 1), [])

  // Back to the list after a flow ended (the uninstalled program is gone): reload once. A scan that finished while the
  // flow was open is applied then too, never under the flow. Both keys move in the same render, so one fetch runs.
  const phase = uninstall.state.phase
  const [lastPhase, setLastPhase] = useState(phase)
  const [scanKey, setScanKey] = useState(scanDoneCount)
  if (phase !== lastPhase) {
    setLastPhase(phase)
    if (phase === 'idle') setReloadKey((k) => k + 1)
  }
  if (phase === 'idle' && scanKey !== scanDoneCount) setScanKey(scanDoneCount)

  // Initial load, and again after every finished scan (sizes turn from estimated to measured).
  useEffect(() => {
    let live = true
    Promise.all([bridge.call<AppsListResult>('apps.list'), bridge.call<{ staleThresholdMonths: number }>('settings.get').catch(() => null)]).then(
      ([result, settings]) => {
        if (!live) return
        setLoaded({
          result,
          months: settings?.staleThresholdMonths ?? DEFAULT_MONTHS,
          now: new Date(),
        })
        setFailed(false)
      },
      () => live && setFailed(true),
    )
    return () => {
      live = false
    }
  }, [bridge, scanKey, reloadKey])

  // Program icons for each loaded list. A newer list (or unmount) cancels the older request; a stale or failed answer
  // is dropped silently and the initials stay.
  const generation = loaded?.result.generation
  useEffect(() => {
    if (generation === undefined) return
    let live = true
    bridge.call<{ icons: Record<string, string> }>('apps.icons', { generation }).then(
      (r) => live && setIcons({ generation, byId: r.icons }),
      () => {},
    )
    return () => {
      live = false
    }
  }, [bridge, loaded, generation])
  const iconById = icons && icons.generation === generation ? icons.byId : NO_ICONS

  // Close the panel and put focus back on the row it was opened from.
  function closePanel() {
    const row = [...(listBox.current?.querySelectorAll<HTMLElement>('[data-id]') ?? [])].find((el) => el.dataset.id === selectedId)
    setSelectedId(null)
    row?.focus()
  }

  async function openInExplorer(id: string) {
    setError(null)
    try {
      await bridge.call('apps.openInExplorer', { id })
    } catch (e) {
      if (e instanceof BridgeError && e.code === 'stale') reload()
      else setError(errorText(e))
    }
  }

  async function reviewPending(sessionId: string, name: string) {
    setError(null)
    try {
      await uninstall.openPending(sessionId, name)
    } catch (e) {
      const stale = e instanceof BridgeError && e.code === 'stale'
      if (stale) reload()
      setError(stale ? tr.uninstall.staleSession : errorText(e))
    }
  }

  async function forgetPending(sessionId: string) {
    setError(null)
    try {
      await bridge.call('apps.dismiss', { sessionId })
      reload()
    } catch (e) {
      setError(errorText(e))
    }
  }

  const apps = useMemo(() => loaded?.result.apps ?? [], [loaded])
  const months = loaded?.months ?? DEFAULT_MONTHS
  const now = loaded?.now ?? NEVER

  const visible = useMemo(() => {
    const q = query.trim().toLowerCase()
    const matches = apps.filter(
      (a) =>
        (filter === 'all' || (filter === 'store' ? a.kind === 'Store' : isUnused(a, months, now))) &&
        (!q || a.name.toLowerCase().includes(q) || (a.publisher ?? '').toLowerCase().includes(q)),
    )
    return sortApps(matches, sort)
  }, [apps, query, filter, sort, months, now])

  const summary = useMemo(() => {
    const idle = apps.filter((a) => isUnused(a, months, now))
    // Only sizes somebody measured or estimated; none known leaves the figure out rather than showing 0 B.
    const sizes = idle.map(knownSize).filter((s): s is number => s !== null)
    return tr.apps.summary(apps.length, idle.length, months, sizes.length > 0 ? sizes.reduce((sum, s) => sum + s, 0) : null)
  }, [apps, months, now])

  // A reload may drop the selected program (uninstalled elsewhere): the panel then shows nothing.
  const selected = apps.find((a) => a.id === selectedId) ?? null

  // The flow takes over the whole content area.
  if (uninstall.state.phase !== 'idle') {
    return (
      <main className="screen apps">
        <UninstallFlow bridge={bridge} uninstall={uninstall} elevated={loaded?.result.elevated ?? false} elevateBlocked={elevateBlocked} icons={iconById} onElevate={onElevate} />
      </main>
    )
  }

  return (
    <main className="screen apps">
      <PageHeader title={tr.apps.heading} subtitle={loaded ? summary : undefined} />

      {(error || (failed && loaded)) && (
        <div className="toast error" role="alert">
          <span>{failed ? tr.apps.loadFailed : error}</span>
          {failed && (
            <button type="button" className="link" onClick={reload}>
              {tr.apps.retry}
            </button>
          )}
        </div>
      )}

      {loaded && loaded.result.pending.length > 0 && (
        <section className="ap-pending" aria-label={tr.apps.pendingLabel}>
          {loaded.result.pending.map((p) => (
            <div key={p.sessionId} className="note ap-pend-row">
              <span>{tr.apps.pending(p.name)}</span>
              <button
                type="button"
                className="ghost small"
                aria-label={tr.apps.pendingReviewFor(p.name)}
                onClick={() => void reviewPending(p.sessionId, p.name)}
              >
                {tr.apps.pendingReview}
              </button>
              <button type="button" className="ghost small" aria-label={tr.apps.pendingForgetFor(p.name)} onClick={() => void forgetPending(p.sessionId)}>
                {tr.apps.pendingForget}
              </button>
            </div>
          ))}
        </section>
      )}

      {!loaded ? (
        failed ? (
          <EmptyState
            tone="error"
            title={tr.apps.loadFailed}
            action={
              <button type="button" onClick={reload}>
                {tr.apps.retry}
              </button>
            }
          />
        ) : (
          <Skeleton rows={6} />
        )
      ) : (
        <>
          <input
            type="search"
            className="ap-search"
            aria-label={tr.apps.searchLabel}
            placeholder={tr.apps.searchPlaceholder}
            value={query}
            onChange={(e) => setQuery(e.target.value)}
          />
          <div className="ap-chips">
            <div className="chips" role="group" aria-label={tr.apps.sortLabel}>
              {SORTS.map((k) => (
                <button key={k} type="button" className="chip" aria-pressed={sort === k} onClick={() => setSort(k)}>
                  {tr.apps.sort[k]}
                </button>
              ))}
            </div>
            <div className="chips" role="group" aria-label={tr.apps.filterLabel}>
              {FILTERS.map((f) => (
                <button key={f} type="button" className="chip" aria-pressed={filter === f} onClick={() => setFilter(f)}>
                  {f === 'unused' ? tr.apps.filter.unused(months) : tr.apps.filter[f]}
                </button>
              ))}
            </div>
          </div>

          <div className="ap-body">
            <Card className="ap-listbox">
              <div ref={listBox}>
                {visible.length === 0 ? (
                  <EmptyState title={apps.length === 0 ? tr.apps.noApps : tr.apps.noMatch} />
                ) : (
                  <AppList
                    apps={visible}
                    selectedId={selected?.id ?? null}
                    months={months}
                    now={now}
                    elevated={loaded.result.elevated}
                    icons={iconById}
                    onSelect={setSelectedId}
                  />
                )}
              </div>
            </Card>
            <AppPanel
              app={selected}
              icon={selected ? iconById[selected.id] : undefined}
              elevated={loaded.result.elevated}
              now={now}
              onBack={closePanel}
              onUninstall={uninstall.begin}
              elevateBlocked={elevateBlocked}
              onElevate={onElevate}
              onOpen={(a) => void openInExplorer(a.id)}
            />
          </div>
        </>
      )}
    </main>
  )
}
