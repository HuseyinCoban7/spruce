import { useCallback, useEffect, useRef, useState } from 'react'
import { bridge as defaultBridge, BridgeError, type Bridge } from '../../bridge'
import { formatBytes, shortenPath } from '../../format'
import { tr } from '../../strings/tr'
import Breadcrumb from './Breadcrumb'
import ConfirmDialog from './ConfirmDialog'
import ItemList from './ItemList'
import Treemap from './Treemap'
import type { AppInfo, Crumb, DiskItem, Listing } from './types'

const ROOT_PATH = 'C:\\'
const ROOT_CRUMB: Crumb = { name: ROOT_PATH, path: ROOT_PATH }

type Toast = { kind: 'info' | 'error'; text: string }
interface View {
  crumbs: Crumb[]
  listing: Listing
}
type Phase = 'idle' | 'scanning' | 'done'
interface Progress {
  filesSeen: number
  bytesSeen: number
  currentPath: string
}
interface ScanDone {
  totalBytes: number
  elapsedMs: number
  scannerName: string
  skippedCount: number
  fallbackReason?: string | null
}

function errorText(e: unknown): string {
  return (e instanceof BridgeError && tr.error[e.code]) || tr.error.internal
}

export default function DiskMap({ bridge = defaultBridge }: { bridge?: Bridge }) {
  const [info, setInfo] = useState<AppInfo | null>(null)
  const [phase, setPhase] = useState<Phase>('idle')
  const [progress, setProgress] = useState<Progress | null>(null)
  const [summary, setSummary] = useState<string | null>(null)
  const [fallbackReason, setFallbackReason] = useState<string | null>(null)
  const [fallingBack, setFallingBack] = useState(false)
  // Crumbs and listing are committed together, only after a successful load.
  const [view, setView] = useState<View | null>(null)
  const viewRef = useRef<View | null>(null)
  const [loading, setLoading] = useState(false)
  const [toast, setToast] = useState<Toast | null>(null)
  const [confirming, setConfirming] = useState<DiskItem | null>(null)
  // fullPath of the item whose disk.recycle is in flight (state for rendering, ref for synchronous guarding).
  const [pending, setPending] = useState<string | null>(null)
  const pendingRef = useRef<string | null>(null)
  const latest = useRef(0)

  const fail = useCallback((e: unknown) => setToast({ kind: 'error', text: errorText(e) }), [])

  const load = useCallback(
    async (crumbs: Crumb[]) => {
      const ticket = ++latest.current
      setLoading(true)
      try {
        const l = await bridge.call<Listing>('disk.children', { path: crumbs[crumbs.length - 1].path })
        if (ticket !== latest.current) return
        const next = { crumbs, listing: { ...l, items: [...l.items].sort((a, b) => b.sizeBytes - a.sizeBytes) } }
        viewRef.current = next
        setView(next)
      } catch (e) {
        if (ticket === latest.current) fail(e)
      } finally {
        if (ticket === latest.current) setLoading(false)
      }
    },
    [bridge, fail],
  )

  useEffect(() => {
    bridge.call<AppInfo>('app.info').then(setInfo, fail)
    const offs = [
      bridge.onEvent('scan.progress', (d: Progress) => setProgress(d)),
      bridge.onEvent('scan.fallback', () => {
        // The fallback scan restarts the counters: say why instead of showing a silent reset.
        setProgress(null)
        setFallingBack(true)
      }),
      bridge.onEvent('scan.done', (d: ScanDone) => {
        setPhase('done')
        setFallingBack(false)
        setSummary(
          tr.scan.summary(
            tr.scan.done(d.totalBytes, d.elapsedMs / 1000),
            tr.scan.scanner(d.scannerName),
            d.skippedCount > 0 ? tr.scan.skipped(d.skippedCount) : null,
          ),
        )
        setFallbackReason(d.fallbackReason ?? null)
        void load([ROOT_CRUMB])
      }),
      bridge.onEvent('scan.failed', (d: { message: string }) => {
        setPhase('idle')
        setFallingBack(false)
        setToast({ kind: 'error', text: tr.scan.failed(d.message) })
      }),
    ]
    return () => offs.forEach((off) => off())
  }, [bridge, fail, load])

  // Post-action reloads read the folder the user is in *now*, not at click time.
  const reload = () => (viewRef.current ? load(viewRef.current.crumbs) : Promise.resolve())
  const crumbs = view?.crumbs ?? [ROOT_CRUMB]
  const listing = view?.listing ?? null

  async function startScan() {
    setToast(null)
    setProgress(null)
    setFallingBack(false)
    setPhase('scanning')
    try {
      await bridge.call('scan.start')
    } catch (e) {
      setPhase('idle')
      fail(e)
    }
  }

  function openDir(item: DiskItem) {
    void load([...crumbs, { name: item.name, path: item.fullPath }])
  }

  function navigate(index: number) {
    void load(crumbs.slice(0, index + 1))
  }

  async function openInExplorer(item: DiskItem) {
    try {
      const r = await bridge.call<{ opened: boolean }>('disk.openInExplorer', { path: item.fullPath })
      if (!r.opened) setToast({ kind: 'error', text: tr.toast.explorerFailed })
    } catch (e) {
      fail(e)
    }
  }

  async function addProtection(item: DiskItem) {
    try {
      await bridge.call('protection.add', { path: item.fullPath })
      setToast({ kind: 'info', text: tr.toast.protectAdded(item.name) })
      await reload()
    } catch (e) {
      fail(e)
    }
  }

  function askRecycle(item: DiskItem) {
    if (pendingRef.current === null) setConfirming(item)
  }

  async function recycle(item: DiskItem) {
    setConfirming(null)
    // One recycle at a time: a second request while one is in flight is dropped.
    if (pendingRef.current !== null) return
    pendingRef.current = item.fullPath
    setPending(item.fullPath)
    try {
      const r = await bridge.call<{ outcome: string; detail?: string | null }>('disk.recycle', {
        path: item.fullPath,
        sizeBytes: item.sizeBytes,
        personalConfirmed: item.isPersonal,
      })
      const msg = (r.detail && tr.outcomeDetail[r.detail]) || tr.outcome[r.outcome]
      const text = msg ?? tr.error.internal
      const ok = r.outcome === 'Recycled'
      setToast({ kind: ok ? 'info' : 'error', text })
      if (ok || r.outcome === 'NotFound') await reload()
    } catch (e) {
      fail(e)
    } finally {
      pendingRef.current = null
      setPending(null)
    }
  }

  const scanning = phase === 'scanning'
  const used = info ? info.totalBytes - info.freeBytes : 0

  return (
    <main className="screen">
      <header className="top">
        <div>
          <h1>{tr.diskMap.heading}</h1>
          <p className="usage">{info ? tr.diskMap.usage(info.volume, used, info.totalBytes) : tr.diskMap.infoLoading}</p>
          {info && (
            <div
              className="bar"
              role="progressbar"
              aria-valuemin={0}
              aria-valuemax={info.totalBytes}
              aria-valuenow={used}
              aria-label={tr.diskMap.usage(info.volume, used, info.totalBytes)}
            >
              <div style={{ width: `${Math.min(100, (used / Math.max(1, info.totalBytes)) * 100)}%` }} />
            </div>
          )}
        </div>
        <button type="button" className="primary" disabled={scanning} onClick={startScan}>
          {scanning ? tr.scan.scanning : phase === 'done' ? tr.scan.rescan : tr.scan.start}
        </button>
      </header>

      {info && !info.isElevated && (
        <div className="banner">
          <span>{tr.elevation.banner}</span>
          <button type="button" onClick={() => bridge.call('app.restartElevated').catch(fail)}>
            {tr.elevation.button}
          </button>
        </div>
      )}

      {toast && (
        <div className={`toast ${toast.kind}`} role={toast.kind === 'error' ? 'alert' : 'status'}>
          <span>{toast.text}</span>
          <button type="button" className="link" aria-label={tr.toast.dismiss} onClick={() => setToast(null)}>
            ✕
          </button>
        </div>
      )}

      {scanning && (
        <section className="progress" aria-live="polite">
          {fallingBack && <p className="notice">{tr.scan.fallbackStarted}</p>}
          {progress ? (
            <>
              <strong>{tr.scan.progress(progress.filesSeen, progress.bytesSeen)}</strong>
              <span className="path" title={progress.currentPath}>
                {shortenPath(progress.currentPath)}
              </span>
            </>
          ) : (
            <strong>{tr.scan.scanning}</strong>
          )}
        </section>
      )}

      {!scanning && !listing && <p className="hint">{tr.diskMap.emptyHint}</p>}

      {listing && (
        <>
          <div className="location">
            <Breadcrumb crumbs={crumbs} onNavigate={navigate} />
            <span className="muted">{loading ? tr.diskMap.loading : summary ?? formatBytes(listing.sizeBytes)}</span>
          </div>
          {fallbackReason && <p className="muted fallback-reason">{tr.scan.fallbackReason(fallbackReason)}</p>}
          <Treemap items={listing.items} onOpen={openDir} pendingPath={pending} />
          {listing.items.length === 0 ? (
            <p className="hint">{tr.diskMap.emptyFolder}</p>
          ) : (
            <ItemList
              items={listing.items}
              parentBytes={listing.sizeBytes}
              onOpen={openDir}
              onExplorer={openInExplorer}
              onProtect={addProtection}
              onRecycle={askRecycle}
              pendingPath={pending}
            />
          )}
          {listing.smallFilesCount > 0 && (
            <p className="muted">{tr.diskMap.smallFiles(listing.smallFilesCount, listing.smallFilesBytes)}</p>
          )}
        </>
      )}

      {confirming && (
        <ConfirmDialog
          name={confirming.name}
          sizeBytes={confirming.sizeBytes}
          personal={confirming.isPersonal}
          onConfirm={() => void recycle(confirming)}
          onCancel={() => setConfirming(null)}
        />
      )}
    </main>
  )
}
