import { useCallback, useEffect, useRef, useState } from 'react'
import { bridge as defaultBridge, BridgeError, type Bridge } from '../../bridge'
import { Card } from '../../components/Card'
import { EmptyState } from '../../components/EmptyState'
import { PageHeader } from '../../components/PageHeader'
import { errorText } from '../../errorText'
import { formatBytes, shortenPath } from '../../format'
import { CloseIcon } from '../../shell/icons'
import type { ScanState } from '../../shell/useScan'
import { tr } from '../../strings/tr'
import { AgeHistogram } from './AgeHistogram'
import Breadcrumb from './Breadcrumb'
import { CategoryDonut } from './CategoryDonut'
import { TopBars } from './TopBars'
import type { ChildItem, Crumb, Listing } from './types'

const DEFAULT_ROOT = 'C:\\'

type Toast = { kind: 'info' | 'error'; text: string }
interface View {
  crumbs: Crumb[]
  listing: Listing
}

/** Crumbs from the scan root down to `path` (every segment), or null when `path` is not inside the root. */
function crumbsTo(rootPath: string, path: string): Crumb[] | null {
  const trim = (s: string) => s.replace(/\\+$/, '')
  const root = trim(rootPath)
  if (path.toLowerCase() !== root.toLowerCase() && !path.toLowerCase().startsWith(root.toLowerCase() + '\\')) return null
  const crumbs: Crumb[] = [{ name: rootPath, path: rootPath }]
  let current = root
  for (const name of path.slice(root.length).split('\\').filter(Boolean)) {
    current += '\\' + name
    crumbs.push({ name, path: current })
  }
  return crumbs
}

/**
 * Read-only disk dashboard for the scanned drive or any folder in it: file-type ring, largest children
 * as bars (folders drill down) and a last-used age histogram. Nothing here deletes or moves anything.
 * The app owns the scan; this screen only follows `scan` and loads the root once it is done.
 */
export default function DiskMap({
  bridge = defaultBridge,
  scan,
  onRescan,
  onCancelScan,
  initialPath = null,
  onInitialPathUsed,
}: {
  bridge?: Bridge
  scan: ScanState
  /** Starts a new scan (the shell's), offered when the last one failed or was stopped. */
  onRescan?(): void
  /** Stops the running scan. */
  onCancelScan?(): void
  /** Folder to open instead of the root once the scan result is ready (e.g. from the history screen). */
  initialPath?: string | null
  onInitialPathUsed?(): void
}) {
  // Crumbs and listing are committed together, only after a successful load.
  const [view, setView] = useState<View | null>(null)
  const viewRef = useRef<View | null>(null)
  const [loading, setLoading] = useState(false)
  // The host has no scan result yet (no_scan): a waiting state, not an error.
  const [waiting, setWaiting] = useState(false)
  const [toast, setToast] = useState<Toast | null>(null)
  // Load failed before anything was shown: the message plus the crumbs "Tekrar dene" asks for again.
  const [loadError, setLoadError] = useState<{ text: string; crumbs: Crumb[] } | null>(null)
  // Load ticket: only the newest request may commit its result.
  const latest = useRef(0)

  const fail = useCallback((e: unknown) => setToast({ kind: 'error', text: errorText(e) }), [])

  const load = useCallback(
    async (crumbs: Crumb[], onNotFound?: () => void) => {
      const ticket = ++latest.current
      setLoading(true)
      setLoadError(null)
      try {
        const listing = await bridge.call<Listing>('disk.children', { path: crumbs[crumbs.length - 1].path })
        if (ticket !== latest.current) return
        const next = { crumbs, listing }
        viewRef.current = next
        setView(next)
        setWaiting(false)
      } catch (e) {
        if (ticket !== latest.current) return
        if (onNotFound && e instanceof BridgeError && e.code === 'not_found') onNotFound()
        else if (e instanceof BridgeError && e.code === 'no_scan') setWaiting(true)
        // Nothing on screen yet: show the error in place of the dashboard, with a retry.
        else if (!viewRef.current) setLoadError({ text: errorText(e), crumbs })
        else fail(e)
      } finally {
        if (ticket === latest.current) setLoading(false)
      }
    },
    [bridge, fail],
  )

  // Each finished scan (a new `done` object) shows its root from the top.
  const done = scan.phase === 'done' ? scan.done : undefined
  const rootPath = done?.rootPath || DEFAULT_ROOT
  // Read at scan-done time only: clearing it afterwards must not reload the root.
  const startPath = useRef({ initialPath, onInitialPathUsed })
  useEffect(() => {
    startPath.current = { initialPath, onInitialPathUsed }
  })
  useEffect(() => {
    if (!done) return
    const root = [{ name: rootPath, path: rootPath }]
    const { initialPath: wanted, onInitialPathUsed: used } = startPath.current
    // Fetching from the host is the external sync; load() only flags `loading` before awaiting it.
    if (!wanted) {
      // oxlint-disable-next-line react/set-state-in-effect
      void load(root)
      return
    }
    const target = crumbsTo(rootPath, wanted)
    const missing = () => {
      setToast({ kind: 'info', text: tr.history.folderMissing })
      void load(root)
    }
    if (target) void load(target, missing).then(() => used?.())
    else {
      missing()
      used?.()
    }
  }, [done, rootPath, load])

  // Post-action reloads read the folder the user is in *now*, not at click time.
  const reload = () => (viewRef.current ? load(viewRef.current.crumbs) : Promise.resolve())

  function openDir(item: ChildItem) {
    if (view) void load([...view.crumbs, { name: item.name, path: item.fullPath }])
  }

  function navigate(index: number) {
    if (view) void load(view.crumbs.slice(0, index + 1))
  }

  async function openInExplorer(item: ChildItem) {
    try {
      const r = await bridge.call<{ opened: boolean }>('disk.openInExplorer', { path: item.fullPath })
      if (!r.opened) setToast({ kind: 'error', text: tr.toast.explorerFailed })
    } catch (e) {
      fail(e)
    }
  }

  async function addProtection(item: ChildItem) {
    try {
      await bridge.call('protection.add', { path: item.fullPath })
      setToast({ kind: 'info', text: tr.toast.protectAdded(item.name) })
      await reload()
    } catch (e) {
      fail(e)
    }
  }

  const scanning = scan.phase === 'scanning' || scan.phase === 'idle'

  return (
    <main className="screen diskmap">
      <PageHeader title={tr.diskMap.heading} />

      {toast && (
        <div className={`toast ${toast.kind}`} role={toast.kind === 'error' ? 'alert' : 'status'}>
          <span>{toast.text}</span>
          <button type="button" className="icon-btn" aria-label={tr.toast.dismiss} onClick={() => setToast(null)}>
            <CloseIcon />
          </button>
        </div>
      )}

      {scanning ? (
        <Card className="map-state">
          <p className="map-state-title">
            <span className="pulse" aria-hidden="true" />
            {tr.diskMap.scanning}
          </p>
          <p className="map-state-meta">{tr.scan.progress(scan.filesSeen, scan.bytesSeen)}</p>
          {scan.currentPath && (
            <p className="map-state-path" title={scan.currentPath}>
              {shortenPath(scan.currentPath, 80)}
            </p>
          )}
          {scan.fallback && <p className="note warn">{tr.scan.fallbackStarted}</p>}
          {onCancelScan && (
            <div>
              <button type="button" className="ghost" onClick={onCancelScan}>
                {tr.scan.cancel}
              </button>
            </div>
          )}
        </Card>
      ) : view ? (
        <Dashboard
          view={view}
          loading={loading}
          onNavigate={navigate}
          onOpen={openDir}
          onExplorer={openInExplorer}
          onProtect={addProtection}
        />
      ) : scan.phase === 'failed' ? (
        <EmptyState
          tone="error"
          title={tr.scan.failed(scan.error ?? tr.error.internal)}
          action={
            onRescan && (
              <button type="button" className="primary" onClick={onRescan}>
                {tr.diskMap.retry}
              </button>
            )
          }
        />
      ) : scan.phase === 'cancelled' ? (
        <EmptyState
          title={tr.scan.cancelled}
          text={tr.scan.cancelledHint}
          action={
            onRescan && (
              <button type="button" className="primary" onClick={onRescan}>
                {tr.suggestions.rescan}
              </button>
            )
          }
        />
      ) : waiting ? (
        <EmptyState title={tr.diskMap.waiting} text={tr.diskMap.waitingHint} />
      ) : loadError ? (
        <Card className="map-state">
          <p className="map-state-title" role="alert">
            {loadError.text}
          </p>
          <div>
            <button type="button" onClick={() => void load(loadError.crumbs)}>
              {tr.diskMap.retry}
            </button>
          </div>
        </Card>
      ) : (
        <EmptyState title={tr.diskMap.loading} />
      )}
    </main>
  )
}

function Dashboard(props: {
  view: View
  loading: boolean
  onNavigate(index: number): void
  onOpen(item: ChildItem): void
  onExplorer(item: ChildItem): void
  onProtect(item: ChildItem): void
}) {
  const { view, loading, onNavigate, onOpen, onExplorer, onProtect } = props
  const { listing, crumbs } = view

  return (
    <>
      <div className="location">
        <Breadcrumb crumbs={crumbs} onNavigate={onNavigate} />
        <span className="location-size">{formatBytes(listing.sizeBytes)}</span>
        {loading && <span className="location-loading">{tr.diskMap.loading}</span>}
      </div>

      {listing.sizeBytes > 0 ? (
        <>
          <div className="dash-row">
            <Card className="types-panel" title={tr.diskMap.typesHeading} aria-label={tr.diskMap.typesHeading}>
              <CategoryDonut categories={listing.breakdown.categories} total={listing.sizeBytes} />
            </Card>
            <Card className="bars-panel" title={tr.diskMap.barsHeading} aria-label={tr.diskMap.barsHeading}>
              <TopBars
                items={listing.items}
                rest={listing.rest}
                parentBytes={listing.sizeBytes}
                onOpen={onOpen}
                onExplorer={onExplorer}
                onProtect={onProtect}
              />
              {listing.smallFilesCount > 0 && (
                <p className="panel-foot">{tr.diskMap.smallFiles(listing.smallFilesCount, listing.smallFilesBytes)}</p>
              )}
            </Card>
          </div>
          <Card className="ages-panel" title={tr.diskMap.agesHeading} aria-label={tr.diskMap.agesHeading}>
            <AgeHistogram ages={listing.breakdown.ages} />
          </Card>
        </>
      ) : (
        <EmptyState title={tr.diskMap.emptyFolder} />
      )}
    </>
  )
}
