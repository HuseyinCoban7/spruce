import type { JSX } from 'react'
import { formatBytes, shortenPath } from '../../format'
import { AlertIcon, CheckIcon } from '../../shell/icons'
import type { ScanState } from '../../shell/useScan'
import { tr } from '../../strings/tr'

/** Placeholder home screen until Plan 2's cleanup suggestions: shows the auto scan's progress and result. */
export function Suggestions({ scan, onRetry }: { scan: ScanState; onRetry(): void }): JSX.Element {
  const { phase, done } = scan

  return (
    <main className="screen suggestions">
      <h1 className="visually-hidden">{tr.suggestions.heading}</h1>
      {/* Announces phase changes only; the hero's counters tick too often for a live region. */}
      <p className="visually-hidden" role="status">
        {phase === 'done' ? tr.suggestions.doneLabel : phase === 'failed' ? tr.suggestions.failedLabel : tr.scan.scanning}
      </p>

      <section className={`hero hero-${phase}`} aria-label={tr.suggestions.heroLabel}>
        {phase === 'done' && done ? (
          <>
            <div className="hero-body">
              <p className="hero-label">{tr.suggestions.doneLabel}</p>
              <p className="hero-big">{formatBytes(done.totalBytes)}</p>
              <p className="hero-meta">{tr.suggestions.doneMeta(done.elapsedMs / 1000, tr.scan.scanner(done.scannerName))}</p>
            </div>
            <div className="orb orb-done" aria-hidden="true">
              <CheckIcon />
            </div>
          </>
        ) : phase === 'failed' ? (
          <>
            <div className="hero-body">
              <p className="hero-label">{tr.suggestions.failedLabel}</p>
              <p className="hero-message">{tr.scan.failed(scan.error ?? tr.error.internal)}</p>
            </div>
            <button type="button" className="primary hero-action" onClick={onRetry}>
              {tr.suggestions.retry}
            </button>
          </>
        ) : (
          <>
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
          </>
        )}
      </section>

      {phase === 'scanning' && scan.fallback && <p className="note warn">{tr.scan.fallbackStarted}</p>}
      {phase === 'done' && done && done.skippedCount > 0 && (
        <p className="note">
          <AlertIcon />
          {tr.scan.skipped(done.skippedCount)}
        </p>
      )}
      {phase === 'done' && done?.fallbackReason && (
        <p className="note">
          <AlertIcon />
          {tr.scan.fallbackReason(done.fallbackReason)}
        </p>
      )}

      <section className="soon" aria-labelledby="soon-title">
        <div className="soon-head">
          <h2 id="soon-title">{tr.suggestions.comingSoonTitle}</h2>
          <p className="muted">{tr.suggestions.comingSoon}</p>
        </div>
        <ul className="soon-list">
          {tr.suggestions.preview.map((name, i) => (
            <li key={name} className={`soon-row tone-${i}`}>
              <span className="soon-dot" aria-hidden="true" />
              <span>{name}</span>
              <span className="soon-skeleton" aria-hidden="true" />
            </li>
          ))}
        </ul>
      </section>
    </main>
  )
}
