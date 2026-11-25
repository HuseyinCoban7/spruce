import { useCallback, useEffect, useRef, useState, type JSX } from 'react'
import { BridgeError, type Bridge } from '../../bridge'
import { ConfirmDialog } from '../../components/ConfirmDialog'
import { formatBytes, shortenPath } from '../../format'
import { AlertIcon, TrashIcon } from '../../shell/icons'
import type { ScanState } from '../../shell/useScan'
import { tr } from '../../strings/tr'
import { CategoryRow } from './CategoryRow'
import { TONE } from './meta'
import { CleanConfirm, CleanProgressCard, CleanResultCard, type CleanOutcome } from './CleanFlow'
import { ReviewPanel } from './ReviewPanel'
import {
  CATEGORIES,
  isPreselected,
  isSelectable,
  type Category,
  type CleanDone,
  type CleanProgress,
  type SuggestionItem,
  type SuggestionSet,
  type SuggestionsReply,
} from './types'

type Status = 'loading' | 'computing' | 'ready' | 'none'
type Clean = { stage: 'idle' } | ({ stage: 'running' } & CleanProgress) | { stage: 'over'; outcome: CleanOutcome }
type Notice = { kind: 'info' | 'error'; text: string }
type Selection = { generation: number; ids: ReadonlySet<string> }

const IDLE: Clean = { stage: 'idle' }
const errorText = (e: unknown) => (e instanceof BridgeError && tr.error[e.code]) || tr.error.internal
const sum = (items: SuggestionItem[]) => items.reduce((n, i) => n + i.sizeBytes, 0)

interface Props {
  bridge: Bridge
  scan: ScanState
  /** Starts a new disk scan (the shell's useScan). */
  onRescan(): void
}

/** Home screen: what can be cleaned safely, why, and the confirm → progress → result clean flow. */
export function Suggestions({ bridge, scan, onRescan }: Props): JSX.Element {
  const [status, setStatus] = useState<Status>('loading')
  const [set, setSet] = useState<SuggestionSet | null>(null)
  const [selection, setSelection] = useState<Selection>({ generation: -1, ids: new Set() })
  const [reviewing, setReviewing] = useState<Category | null>(null)
  const [confirming, setConfirming] = useState(false)
  const [binConfirm, setBinConfirm] = useState<'row' | 'all' | null>(null)
  const [clean, setClean] = useState<Clean>(IDLE)
  const [notice, setNotice] = useState<Notice | null>(null)
  // Only the newest suggestions.get reply counts; late replies of older calls are dropped.
  const loadSeq = useRef(0)
  // Whether the running clean includes leftovers / stale files (moved to the bin) — picks the result wording.
  const recycled = useRef(true)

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
        setNotice({ kind: 'error', text: errorText(e) })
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
        setClean((c) => (c.stage === 'over' ? IDLE : c))
        void load()
      }),
      bridge.onEvent('clean.progress', (d: CleanProgress) => setClean({ stage: 'running', ...d })),
      bridge.onEvent('clean.done', (d: CleanDone) => {
        // The host drops its suggestions after a clean: show the result, not an empty list.
        loadSeq.current++
        setSet(null)
        setStatus('none')
        setClean({ stage: 'over', outcome: { kind: 'done', result: d, recycled: recycled.current } })
      }),
      bridge.onEvent('clean.failed', (d: { message: string }) =>
        setClean({ stage: 'over', outcome: { kind: 'failed', message: d.message } }),
      ),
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
    const ids = chosen.map((i) => i.id)
    if (ids.length === 0) return // the host rejects an empty list
    recycled.current = chosen.some((i) => i.category !== 'Caches')
    setNotice(null)
    setClean({ stage: 'running', done: 0, total: ids.length, name: '' })
    try {
      await bridge.call('suggestions.clean', { ids, personalConfirmed })
    } catch (e) {
      setClean((c) => (c.stage === 'running' ? IDLE : c))
      if (e instanceof BridgeError && e.code === 'stale') {
        setNotice({ kind: 'info', text: tr.suggestions.stale })
        void load()
      } else if (e instanceof BridgeError && e.code === 'clean_busy') {
        setNotice({ kind: 'error', text: tr.clean.busy })
      } else {
        setNotice({ kind: 'error', text: errorText(e) })
      }
    }
  }

  async function emptyBin() {
    setBinConfirm(null)
    try {
      const r = await bridge.call<{ emptied: boolean }>('suggestions.emptyRecycleBin')
      setNotice(r.emptied ? { kind: 'info', text: tr.recycleBin.emptied } : { kind: 'error', text: tr.recycleBin.failed })
      if (set) void load() // refresh the bin's size
    } catch (e) {
      setNotice({ kind: 'error', text: errorText(e) })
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
    setClean(IDLE)
    setNotice(null)
    setStatus('loading')
    onRescan()
  }

  const closeReview = useCallback(() => setReviewing(null), [])

  const { phase, done } = scan
  const view =
    clean.stage !== 'idle'
      ? 'clean'
      : phase === 'failed'
        ? 'scanFailed'
        : phase !== 'done'
          ? 'scanning'
          : status === 'ready' && set
            ? 'ready'
            : status === 'none'
              ? 'none'
              : 'computing'

  const statusText = {
    clean:
      clean.stage === 'running'
        ? tr.clean.running
        : clean.stage === 'over' && clean.outcome.kind === 'failed'
          ? tr.clean.failedLabel
          : tr.clean.doneLabel,
    scanFailed: tr.suggestions.failedLabel,
    scanning: tr.scan.scanning,
    ready: tr.suggestions.readyLabel,
    none: tr.suggestions.noneLabel,
    computing: tr.suggestions.computing,
  }[view]

  const scanMeta = done && <p className="hero-sub">{tr.suggestions.scanMeta(done.elapsedMs / 1000, tr.scan.scanner(done.scannerName))}</p>

  return (
    <main className="screen suggestions">
      <h1 className="visually-hidden">{tr.suggestions.heading}</h1>
      {/* Announces phase changes only; counters and totals change too often for a live region. */}
      <p className="visually-hidden" role="status">
        {statusText}
      </p>

      {notice && (
        <div className={`toast ${notice.kind}`} role={notice.kind === 'error' ? 'alert' : 'status'}>
          <span>{notice.text}</span>
          <button type="button" className="link" aria-label={tr.toast.dismiss} onClick={() => setNotice(null)}>
            ✕
          </button>
        </div>
      )}

      {view === 'clean' && clean.stage === 'running' && <CleanProgressCard done={clean.done} total={clean.total} name={clean.name} />}
      {view === 'clean' && clean.stage === 'over' && (
        <CleanResultCard outcome={clean.outcome} onRescan={rescan} onEmptyBin={() => setBinConfirm('all')} />
      )}

      {view === 'scanFailed' && (
        <section className="hero hero-failed" aria-label={tr.suggestions.heroLabel}>
          <div className="hero-body">
            <p className="hero-label">{tr.suggestions.failedLabel}</p>
            <p className="hero-message">{tr.scan.failed(scan.error ?? tr.error.internal)}</p>
          </div>
          <button type="button" className="primary hero-action" onClick={onRescan}>
            {tr.suggestions.retry}
          </button>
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
        <section className="hero" aria-label={tr.suggestions.heroLabel}>
          <div className="hero-body">
            <p className="hero-label">{tr.suggestions.noneLabel}</p>
            <p className="hero-message">{tr.suggestions.noneHint}</p>
            {scanMeta}
          </div>
          <button type="button" className="primary hero-action" onClick={rescan}>
            {tr.suggestions.rescan}
          </button>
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
              disabled={chosen.length === 0}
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
                disabled={set.recycleBin.count === 0}
                onClick={() => setBinConfirm('row')}
              >
                {tr.recycleBin.action}
              </button>
            </div>
          </section>
        </>
      )}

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
        />
      )}

      {view === 'ready' && confirming && (
        <CleanConfirm
          count={chosen.length}
          bytes={chosenBytes}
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
