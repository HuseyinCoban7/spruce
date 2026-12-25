import { useCallback, useEffect, useRef, useState, type JSX } from 'react'
import { BridgeError, type Bridge } from '../../bridge'
import { ConfirmDialog } from '../../components/ConfirmDialog'
import { EmptyState } from '../../components/EmptyState'
import { PageHeader } from '../../components/PageHeader'
import { errorText } from '../../errorText'
import { formatBytes, shortenPath } from '../../format'
import { AlertIcon, CloseIcon, TrashIcon } from '../../shell/icons'
import type { CleanApi } from '../../shell/useClean'
import type { ScanState } from '../../shell/useScan'
import { tr } from '../../strings/tr'
import { CategoryRow } from './CategoryRow'
import { ScheduleOffer } from './ScheduleOffer'
import { TONE } from './meta'
import { CleanConfirm, CleanProgressCard, CleanResultCard } from './CleanFlow'
import { ReviewPanel } from './ReviewPanel'
import {
  CATEGORIES,
  isPreselected,
  isSelectable,
  type Category,
  type SuggestionItem,
  type SuggestionSet,
  type SuggestionsReply,
} from './types'

type Status = 'loading' | 'computing' | 'ready' | 'none' | 'error'
type Notice = { kind: 'info' | 'error'; text: string }
type Selection = { generation: number; ids: ReadonlySet<string> }

const sum = (items: SuggestionItem[]) => items.reduce((n, i) => n + i.sizeBytes, 0)

interface Props {
  bridge: Bridge
  scan: ScanState
  /** The shell's clean and bin-emptying operations (useClean): they outlive this screen. */
  clean: CleanApi
  /** Starts a new disk scan (the shell's useScan). */
  onRescan(): void
  /** Stops the running scan. */
  onCancelScan(): void
  /** Restarts the app elevated (the shell's), so admin rows become cleanable. */
  onElevate(): void
  /** False outside Program Files: restart-as-administrator buttons are disabled with the reason (F1). */
  elevateBlocked: string | null
}

/** Home screen: what can be cleaned safely, why, and the confirm → progress → result clean flow. */
export function Suggestions({ bridge, scan, clean, onRescan, onCancelScan, onElevate, elevateBlocked }: Props): JSX.Element {
  const [status, setStatus] = useState<Status>('loading')
  const [set, setSet] = useState<SuggestionSet | null>(null)
  const [selection, setSelection] = useState<Selection>({ generation: -1, ids: new Set() })
  const [reviewing, setReviewing] = useState<Category | null>(null)
  const [confirming, setConfirming] = useState(false)
  const [binConfirm, setBinConfirm] = useState<'row' | 'all' | null>(null)
  const [notice, setNotice] = useState<Notice | null>(null)
  const [loadError, setLoadError] = useState('')
  // Only the newest suggestions.get reply counts; late replies of older calls are dropped.
  const loadSeq = useRef(0)

  const load = useCallback(async () => {
    const seq = ++loadSeq.current
    try {
      const r = await bridge.call<SuggestionsReply>('suggestions.get')
      if (seq !== loadSeq.current) return
      if (r.computing) {
        setStatus('computing')
        return
      }
      setSet(r)
      // A new generation starts from the defaults; a reload of the same one keeps the user's ticks.
      setSelection((s) =>
        s.generation === r.generation ? s : { generation: r.generation, ids: new Set(r.items.filter(isPreselected).map((i) => i.id)) },
      )
      setStatus('ready')
    } catch (e) {
      if (seq !== loadSeq.current) return
      if (e instanceof BridgeError && e.code === 'no_scan') {
        setSet(null)
        setStatus('none')
      } else {
        setLoadError(errorText(e))
        setStatus('error')
      }
    }
  }, [bridge])

  useEffect(() => {
    const offs = [
      bridge.onEvent('suggestions.ready', () => {
        // A new set replaces the one any open panel or confirm was built from.
        setReviewing(null)
        setConfirming(false)
        setStatus('loading')
        void load()
      }),
    ]
    // Fetching from the host is the external sync; load() sets state only after the reply.
    // oxlint-disable-next-line react/set-state-in-effect
    void load()
    const seq = loadSeq
    return () => {
      seq.current++ // drop replies that land after unmount
      offs.forEach((off) => off())
    }
  }, [bridge, load])

  // Reload whenever a scan finishes, also one that sent no suggestions.ready (e.g. the engine failed).
  const prevPhase = useRef(scan.phase)
  useEffect(() => {
    const was = prevPhase.current
    prevPhase.current = scan.phase
    // oxlint-disable-next-line react/set-state-in-effect
    if (scan.phase === 'done' && was !== 'done') void load()
  }, [scan.phase, load])

  const items = set?.items ?? []
  const chosen = items.filter((i) => isSelectable(i) && selection.ids.has(i.id))
  const chosenBytes = sum(chosen)

  function toggle(id: string) {
    const target = items.find((i) => i.id === id)
    if (!target || !isSelectable(target)) return
    setSelection((s) => {
      const ids = new Set(s.ids)
      if (ids.has(id)) ids.delete(id)
      else ids.add(id)
      return { ...s, ids }
    })
  }

  function toggleAll(category: Category, select: boolean) {
    const ids = items.filter((i) => i.category === category && isSelectable(i)).map((i) => i.id)
    setSelection((s) => {
      const next = new Set(s.ids)
      ids.forEach((id) => (select ? next.add(id) : next.delete(id)))
      return { ...s, ids: next }
    })
  }

  async function startClean(personalConfirmed: boolean) {
    setConfirming(false)
    setNotice(null)
    const recycled = chosen.some((i) => i.category !== 'Caches')
    try {
      await clean.start(
        chosen.map((i) => i.id),
        personalConfirmed,
        recycled,
      )
    } catch (e) {
      if (e instanceof BridgeError && e.code === 'stale') {
        setNotice({ kind: 'info', text: tr.suggestions.stale })
        void load()
      } else if (e instanceof BridgeError && e.code === 'not_confirmed') {
        // Refused in the elevated copy's own window: nothing happened.
        setNotice({ kind: 'info', text: tr.error.not_confirmed })
      } else {
        setNotice({ kind: 'error', text: errorText(e) })
      }
    }
  }

  async function emptyBin() {
    setBinConfirm(null)
    setNotice(null)
    const refresh = clean.state.phase === 'idle' && set !== null
    try {
      const emptied = await clean.emptyBin()
      setNotice(emptied ? { kind: 'info', text: tr.recycleBin.emptied } : { kind: 'error', text: tr.recycleBin.failed })
      if (refresh) void load() // refresh the bin's size
    } catch (e) {
      const refused = e instanceof BridgeError && e.code === 'not_confirmed'
      setNotice({ kind: refused ? 'info' : 'error', text: errorText(e) })
    }
  }

  async function openInExplorer(item: SuggestionItem) {
    try {
      const r = await bridge.call<{ opened: boolean }>('disk.openInExplorer', { path: item.fullPath })
      if (!r.opened) setNotice({ kind: 'error', text: tr.toast.explorerFailed })
    } catch (e) {
      setNotice({ kind: 'error', text: errorText(e) })
    }
  }

  function rescan() {
    // The host refuses a scan while the bin is being emptied (the buttons are disabled then too).
    if (clean.emptying) return
    clean.reset()
    setNotice(null)
    setStatus('loading')
    onRescan()
  }

  const closeReview = useCallback(() => setReviewing(null), [])

  const { phase, done } = scan
  const cleaning = clean.state
  const busy = clean.emptying
  const view =
    cleaning.phase !== 'idle'
      ? 'clean'
      : phase === 'failed'
        ? 'scanFailed'
        : phase === 'cancelled'
          ? 'scanCancelled'
          : phase !== 'done'
            ? 'scanning'
            : status === 'ready' && set
              ? 'ready'
              : status === 'none'
                ? 'none'
                : status === 'error'
                  ? 'loadFailed'
                  : 'computing'

  const statusText = {
    clean:
      cleaning.phase === 'running'
        ? tr.clean.running
        : cleaning.phase === 'over' && cleaning.outcome.kind === 'failed'
          ? tr.clean.failedLabel
          : tr.clean.doneLabel,
    // Failures are announced by their alert below; saying them here too would read them twice.
    loadFailed: '',
    scanFailed: '',
    scanCancelled: tr.scan.cancelled,
    scanning: tr.scan.scanning,
    ready: tr.suggestions.readyLabel,
    none: tr.suggestions.noneLabel,
    computing: tr.suggestions.computing,
  }[view]

  const scanMeta = done && <p className="hero-sub">{tr.suggestions.scanMeta(done.elapsedMs / 1000, tr.scan.scanner(done.scannerName))}</p>

  return (
    <main className="screen suggestions">
      <PageHeader
        title={tr.suggestions.heading}
        actions={
          view === 'ready' && (
            <button type="button" className="ghost" disabled={busy} onClick={rescan}>
              {tr.suggestions.rescan}
            </button>
          )
        }
      />
      {/* Announces phase changes only; counters and totals change too often for a live region. */}
      <p className="visually-hidden" role="status">
        {statusText}
      </p>
      {busy && (
        <p className="note busy">
          <span className="pulse" aria-hidden="true" />
          {tr.recycleBin.emptying}
        </p>
      )}

      {notice && (
        <div className={`toast ${notice.kind}`} role={notice.kind === 'error' ? 'alert' : 'status'}>
          <span>{notice.text}</span>
          <button type="button" className="icon-btn" aria-label={tr.toast.dismiss} onClick={() => setNotice(null)}>
            <CloseIcon />
          </button>
        </div>
      )}

      {view === 'clean' && cleaning.phase === 'running' && (
        <CleanProgressCard done={cleaning.done} total={cleaning.total} name={cleaning.name} />
      )}
      {view === 'clean' && cleaning.phase === 'over' && (
        <CleanResultCard outcome={cleaning.outcome} busy={busy} onRescan={rescan} onEmptyBin={() => setBinConfirm('all')} />
      )}

      {view === 'scanFailed' && (
        <section aria-label={tr.suggestions.heroLabel}>
          <EmptyState
            tone="error"
            title={tr.suggestions.failedLabel}
            text={tr.scan.failed(scan.error ?? tr.error.internal)}
            action={
              <button type="button" className="primary" disabled={busy} onClick={rescan}>
                {tr.suggestions.retry}
              </button>
            }
          />
        </section>
      )}

      {view === 'scanCancelled' && (
        <section aria-label={tr.suggestions.heroLabel}>
          <EmptyState
            title={tr.scan.cancelled}
            text={tr.scan.cancelledHint}
            action={
              <button type="button" className="primary" disabled={busy} onClick={rescan}>
                {tr.suggestions.rescan}
              </button>
            }
          />
        </section>
      )}

      {view === 'loadFailed' && (
        <section aria-label={tr.suggestions.heroLabel}>
          <EmptyState
            tone="error"
            title={tr.suggestions.loadFailed}
            text={loadError}
            action={
              <button
                type="button"
                className="primary"
                onClick={() => {
                  setStatus('loading')
                  void load()
                }}
              >
                {tr.suggestions.retry}
              </button>
            }
          />
        </section>
      )}

      {view === 'scanning' && (
        <section className="hero hero-scanning" aria-label={tr.suggestions.heroLabel}>
          <div className="hero-body">
            <p className="hero-label">
              <span className="pulse" aria-hidden="true" />
              {tr.scan.scanning}
            </p>
            <p className="hero-big">{formatBytes(scan.bytesSeen)}</p>
            <p className="hero-meta">{tr.item.files(scan.filesSeen)}</p>
            {scan.currentPath && (
              <p className="hero-path" title={scan.currentPath}>
                {shortenPath(scan.currentPath, 80)}
              </p>
            )}
          </div>
          <button type="button" className="ghost" onClick={onCancelScan}>
            {tr.scan.cancel}
          </button>
          <div className="orb orb-spin" aria-hidden="true" />
          <div className="sweep" aria-hidden="true" />
        </section>
      )}

      {view === 'computing' && (
        <section className="hero hero-scanning" aria-label={tr.suggestions.heroLabel}>
          <div className="hero-body">
            <p className="hero-label">
              <span className="pulse" aria-hidden="true" />
              {tr.suggestions.computing}
            </p>
            {done && <p className="hero-big">{formatBytes(done.totalBytes)}</p>}
            {scanMeta}
          </div>
          <div className="orb orb-spin" aria-hidden="true" />
          <div className="sweep" aria-hidden="true" />
        </section>
      )}

      {view === 'none' && (
        <section aria-label={tr.suggestions.heroLabel}>
          <EmptyState
            title={tr.suggestions.noneLabel}
            text={tr.suggestions.noneHint}
            action={
              <button type="button" className="primary" disabled={busy} onClick={rescan}>
                {tr.suggestions.rescan}
              </button>
            }
          />
          {scanMeta}
        </section>
      )}

      {view === 'ready' && set && (
        <>
          <section className="hero hero-ready" aria-label={tr.suggestions.heroLabel}>
            <div className="hero-body">
              <p className="hero-label">{tr.suggestions.safeLabel}</p>
              <p className="hero-big">{formatBytes(chosenBytes)}</p>
              <p className="hero-meta">
                {tr.suggestions.selectedCount(chosen.length)} · {tr.suggestions.safeHint}
              </p>
              <div className="hero-bar" aria-hidden="true">
                {CATEGORIES.map((c) => {
                  const bytes = sum(chosen.filter((i) => i.category === c))
                  return bytes > 0 ? <span key={c} className={TONE[c]} style={{ flexGrow: bytes }} /> : null
                })}
              </div>
              {scanMeta}
            </div>
            <button
              type="button"
              className="primary hero-action"
              disabled={chosen.length === 0 || busy}
              onClick={() => setConfirming(true)}
            >
              {tr.suggestions.cleanSelected}
            </button>
          </section>

          <section aria-label={tr.suggestions.categoriesLabel}>
            <ul className="cat-list">
              {CATEGORIES.map((c) => (
                <CategoryRow
                  key={c}
                  category={c}
                  items={items.filter((i) => i.category === c)}
                  selected={selection.ids}
                  onToggleAll={toggleAll}
                  onReview={setReviewing}
                />
              ))}
            </ul>
          </section>

          <section className="bin-row" aria-label={tr.recycleBin.title}>
            <span className="cat-tile tone-bin" aria-hidden="true">
              <TrashIcon />
            </span>
            <div className="cat-text">
              <h3>{tr.recycleBin.title}</h3>
              <p className="cat-desc">{tr.recycleBin.desc}</p>
              <p className="cat-meta">
                {set.recycleBin.count > 0 ? tr.recycleBin.meta(set.recycleBin.count, set.recycleBin.bytes) : tr.recycleBin.isEmpty}
              </p>
            </div>
            <div className="cat-side">
              <button
                type="button"
                className="ghost danger"
                disabled={set.recycleBin.count === 0 || busy}
                onClick={() => setBinConfirm('row')}
              >
                {tr.recycleBin.action}
              </button>
            </div>
          </section>
        </>
      )}

      {/* After the main content: a one-time offer must not push the summary down. */}
      <ScheduleOffer bridge={bridge} />

      {view !== 'clean' && phase === 'scanning' && scan.fallback && <p className="note warn">{tr.scan.fallbackStarted}</p>}
      {view !== 'clean' && phase === 'done' && done && done.skippedCount > 0 && (
        <p className="note">
          <AlertIcon />
          {tr.scan.skipped(done.skippedCount)}
        </p>
      )}
      {view !== 'clean' && phase === 'done' && done?.fallbackReason && (
        <p className="note">
          <AlertIcon />
          {tr.scan.fallbackReason(done.fallbackReason)}
        </p>
      )}

      {view === 'ready' && reviewing && (
        <ReviewPanel
          category={reviewing}
          items={items.filter((i) => i.category === reviewing)}
          selected={selection.ids}
          onToggle={toggle}
          onClose={closeReview}
          onOpenInExplorer={openInExplorer}
          onElevate={onElevate}
          elevateBlocked={elevateBlocked}
        />
      )}

      {view === 'ready' && confirming && (
        <CleanConfirm
          count={chosen.length}
          bytes={chosenBytes}
          recycleBytes={sum(chosen.filter((i) => i.category !== 'Caches'))}
          recycleBudgetBytes={set?.recycleBudgetBytes}
          deletes={chosen.some((i) => i.category === 'Caches')}
          recycles={chosen.some((i) => i.category !== 'Caches')}
          hasPersonal={chosen.some((i) => i.isPersonal)}
          onConfirm={(personal) => void startClean(personal)}
          onCancel={() => setConfirming(false)}
        />
      )}

      {binConfirm && (
        <ConfirmDialog
          title={tr.recycleBin.confirmTitle}
          confirmLabel={tr.recycleBin.action}
          danger
          onConfirm={() => void emptyBin()}
          onCancel={() => setBinConfirm(null)}
        >
          <p>
            {binConfirm === 'row' && set
              ? tr.recycleBin.confirmBody(set.recycleBin.count, set.recycleBin.bytes)
              : tr.recycleBin.confirmBodyAll}
          </p>
        </ConfirmDialog>
      )}
    </main>
  )
}
