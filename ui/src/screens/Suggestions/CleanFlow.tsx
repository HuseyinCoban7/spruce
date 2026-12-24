import { useEffect, useRef, useState } from 'react'
import { ConfirmDialog } from '../../components/ConfirmDialog'
import { formatBytes } from '../../format'
import { AlertIcon, CheckIcon, TrashIcon } from '../../shell/icons'
import type { CleanOutcome } from '../../shell/useClean'
import { tr } from '../../strings/tr'
import type { CleanProgress } from './types'

/**
 * Step 1: summary of what happens to the selection; personal files need an extra, explicit tick. Warns when what goes
 * to the Recycle Bin exceeds the room left in it (the host then skips what does not fit as bin_full).
 */
export function CleanConfirm({
  count,
  bytes,
  recycleBytes,
  recycleBudgetBytes,
  recycles,
  deletes,
  hasPersonal,
  onConfirm,
  onCancel,
}: {
  count: number
  bytes: number
  /** Selected bytes that go to the Recycle Bin (leftovers and stale files; caches are deleted). */
  recycleBytes: number
  /** Room left in the bin; null / undefined when unknown (no warning). */
  recycleBudgetBytes?: number | null
  /** The selection holds something that goes to the Recycle Bin / that is deleted for good. */
  recycles: boolean
  deletes: boolean
  hasPersonal: boolean
  onConfirm(personalConfirmed: boolean): void
  onCancel(): void
}) {
  const [personalOk, setPersonalOk] = useState(false)
  const overBudget = recycleBudgetBytes != null && recycleBytes > recycleBudgetBytes
  return (
    <ConfirmDialog
      title={tr.clean.confirmTitle}
      confirmLabel={tr.clean.confirm}
      confirmDisabled={hasPersonal && !personalOk}
      onConfirm={() => onConfirm(hasPersonal && personalOk)}
      onCancel={onCancel}
    >
      <p>{tr.clean.summary(count, bytes, recycles, deletes)}</p>
      {overBudget && (
        <p className="note warn" role="alert">
          <AlertIcon />
          {tr.clean.binFullWarning(recycleBytes, recycleBudgetBytes)}
        </p>
      )}
      {hasPersonal && (
        <label className="consent">
          <input type="checkbox" className="check" checked={personalOk} onChange={(e) => setPersonalOk(e.target.checked)} />
          <span>{tr.clean.personalConfirm}</span>
        </label>
      )}
    </ConfirmDialog>
  )
}

/** Step 2: per-item progress, in place of the hero. */
export function CleanProgressCard({ done, total, name }: CleanProgress) {
  const headingRef = useRef<HTMLHeadingElement>(null)
  // The confirm dialog and its trigger are gone: put keyboard and screen-reader focus on the progress.
  useEffect(() => headingRef.current?.focus(), [])
  return (
    <section className="hero hero-cleaning" aria-label={tr.suggestions.heroLabel}>
      <div className="hero-body">
        <h2 ref={headingRef} className="hero-label" tabIndex={-1}>
          <span className="pulse" aria-hidden="true" />
          {tr.clean.running}
        </h2>
        <p className="hero-message">{tr.clean.progress(done, total, name)}</p>
        <div
          className="progress"
          role="progressbar"
          aria-label={tr.clean.running}
          aria-valuemin={0}
          aria-valuemax={total}
          aria-valuenow={done}
        >
          <div style={{ width: `${total > 0 ? (done / total) * 100 : 0}%` }} />
        </div>
      </div>
      <div className="orb orb-spin" aria-hidden="true" />
    </section>
  )
}

/** Step 3: what was cleaned, what was skipped and why; the host has dropped its suggestions, so offer a rescan. */
export function CleanResultCard({
  outcome,
  busy,
  onRescan,
  onEmptyBin,
}: {
  outcome: CleanOutcome
  /** The bin is being emptied: the host refuses scans meanwhile. */
  busy: boolean
  onRescan(): void
  onEmptyBin(): void
}) {
  const rescan = (
    <button type="button" className="primary hero-action" disabled={busy} onClick={onRescan}>
      {tr.suggestions.rescan}
    </button>
  )

  if (outcome.kind === 'failed') {
    return (
      <section className="hero hero-failed" aria-label={tr.suggestions.heroLabel}>
        <div className="hero-body">
          <p className="hero-label">{tr.clean.failedLabel}</p>
          <p className="hero-message">{tr.clean.failed(outcome.message)}</p>
          <p className="hero-meta">{tr.clean.failedHint}</p>
        </div>
        {rescan}
      </section>
    )
  }

  const { result, recycled } = outcome
  return (
    <>
      <section className="hero hero-result" aria-label={tr.suggestions.heroLabel}>
        <div className="hero-body">
          <p className="hero-label">{tr.clean.doneLabel}</p>
          <p className="hero-big">{formatBytes(result.freedBytes)}</p>
          <p className="hero-meta">{tr.clean.cleaned(result.cleaned)}</p>
        </div>
        <div className="orb orb-done" aria-hidden="true">
          <CheckIcon />
        </div>
        {rescan}
      </section>

      <div className="panel result-info">
        <p>{recycled ? tr.clean.freedRecycled(result.freedBytes) : tr.clean.freedDeleted(result.freedBytes)}</p>
        {recycled && (
          <button type="button" className="ghost" disabled={busy} onClick={onEmptyBin}>
            <TrashIcon />
            {tr.recycleBin.actionLong}
          </button>
        )}
      </div>

      {result.skipped.length > 0 && (
        <section className="panel skipped" aria-labelledby="skipped-title">
          <h2 id="skipped-title" className="skipped-title">
            <AlertIcon />
            {tr.clean.skippedTitle(result.skipped.length)}
          </h2>
          <ul className="skipped-list">
            {result.skipped.map((s, n) => (
              <li key={`${s.name}-${s.reason}-${n}`}>
                {tr.clean.skipLine(s.name, tr.clean.skipReasons[s.reason] ?? tr.clean.skipUnknown)}
              </li>
            ))}
          </ul>
        </section>
      )}
    </>
  )
}
