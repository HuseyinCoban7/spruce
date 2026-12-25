import { useEffect, useRef, useState, type ReactNode } from 'react'
import { BridgeError, type Bridge } from '../../bridge'
import { ConfirmDialog } from '../../components/ConfirmDialog'
import { ElevateButton } from '../../components/ElevateButton'
import { errorText } from '../../errorText'
import { formatBytes } from '../../format'
import { AlertIcon, CheckIcon } from '../../shell/icons'
import type { UninstallApi, UninstallState } from '../../shell/useUninstall'
import { tr } from '../../strings/tr'
import { AppIcon } from './AppList'
import { LeftoverList } from './LeftoverList'
import { canSelectLeftover, knownSize, preTicked, type LeftoverRow } from './types'

const flowError = (e: unknown) => (e instanceof BridgeError && e.code === 'stale' ? tr.uninstall.staleSession : errorText(e))

/** 0-based index of the step bar's current step. */
const STEP: Record<Exclude<UninstallState['phase'], 'idle'>, number> = {
  confirm: 0,
  running: 1,
  ended: 1,
  unreadable: 2,
  leftovers: 2,
  cleaning: 2,
  result: 3,
}

function StepBar({ current }: { current: number }) {
  return (
    <ol className="un-steps" aria-label={tr.uninstall.stepsLabel}>
      {tr.uninstall.steps.map((label, i) => (
        <li key={label} className={i < current ? 'done' : i === current ? 'on' : ''} aria-current={i === current ? 'step' : undefined}>
          {i < current ? <CheckIcon /> : `${i + 1} `}
          {label}
        </li>
      ))}
    </ol>
  )
}

const isFileKind = (r: LeftoverRow) => r.kind === 'Folder' || r.kind === 'File'

/** Initial ticks: sure and cache rows the host pre-selected that can be ticked. */
const defaults = (items: LeftoverRow[], elevated: boolean) =>
  new Set(items.filter((r) => preTicked(r, elevated)).map((r) => r.id))

/**
 * The 4-step uninstall flow (Onay, Kaldırıcı, Kalıntılar, Sonuç). It takes over the Uygulamalar content area; the state
 * itself lives in the app-level useUninstall.
 */
export function UninstallFlow({
  bridge,
  uninstall,
  elevated,
  elevateBlocked,
  icons = {},
  onElevate,
}: {
  bridge: Bridge
  uninstall: UninstallApi
  elevated: boolean
  /** False outside Program Files: elevate buttons are disabled with the reason (F1). */
  elevateBlocked: string | null
  icons?: Record<string, string>
  onElevate(): void
}) {
  const { state } = uninstall
  const heading = useRef<HTMLHeadingElement>(null)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [protectedOk, setProtectedOk] = useState(false)
  const [askPersonal, setAskPersonal] = useState(false)
  // Ticks of the open leftover list; kept across a rejected clean, reset for another session.
  const [selection, setSelection] = useState<{ key: string; ids: Set<string> } | null>(null)

  const sessionKey = state.phase === 'leftovers' ? state.sessionId : null
  if (state.phase === 'leftovers' && selection?.key !== sessionKey) {
    setSelection({ key: state.sessionId, ids: defaults(state.items, elevated) })
  }

  // Step changes move focus to the new step's heading.
  const phase = state.phase
  useEffect(() => {
    heading.current?.focus()
  }, [phase])

  async function run(action: () => Promise<unknown>) {
    setError(null)
    setBusy(true)
    try {
      await action()
    } catch (e) {
      setError(flowError(e))
    } finally {
      setBusy(false)
    }
  }

  if (state.phase === 'idle') return null

  let body: ReactNode
  switch (state.phase) {
    case 'confirm': {
      const { app } = state
      const needsAck = app.protection !== null
      const size = knownSize(app)
      body = (
        <div className="panel un-card">
          <div className="ap-head">
            <AppIcon name={app.name} src={icons[app.id]} large />
            <div>
              <h2 ref={heading} tabIndex={-1}>
                {tr.uninstall.confirmTitle(app.name)}
              </h2>
              <div className="muted">
                {[app.publisher, size !== null ? formatBytes(size) : null, tr.apps.installKind[app.kind === 'Store' ? 'Store' : app.scope]]
                  .filter(Boolean)
                  .join(' · ')}
              </div>
            </div>
          </div>
          <ul className="muted un-lines">
            {tr.uninstall.confirmLines.map((l) => (
              <li key={l}>{l}</li>
            ))}
          </ul>
          {app.protection && (
            <div className="ap-warn" role="note">
              <b>{tr.apps.protectedReason(app.protection.reason)}</b>
              {app.protection.dependents.length > 0 && (
                <>
                  <div>{tr.apps.dependentsLabel}</div>
                  <ul>
                    {app.protection.dependents.map((d) => (
                      <li key={d}>
                        <code>{d}</code>
                      </li>
                    ))}
                  </ul>
                </>
              )}
              <label className="consent">
                <input type="checkbox" className="check" checked={protectedOk} onChange={(e) => setProtectedOk(e.target.checked)} />
                <span>{tr.uninstall.protectedAck}</span>
              </label>
            </div>
          )}
          <div className="ap-actions">
            <button
              type="button"
              className="ap-uninstall"
              disabled={busy || (needsAck && !protectedOk)}
              onClick={() => void run(() => uninstall.start(needsAck && protectedOk))}
            >
              {tr.uninstall.start}
            </button>
            <button type="button" onClick={uninstall.cancel}>
              {tr.uninstall.cancel}
            </button>
          </div>
        </div>
      )
      break
    }

    case 'running':
      body = (
        <div className="panel un-card">
          <h2 ref={heading} tabIndex={-1}>
            {state.step === 'Uninstaller' ? tr.uninstall.runningTitle : state.step === 'Verifying' ? tr.uninstall.verifying : tr.uninstall.scanning}
          </h2>
          <p className="muted">{state.app.name}</p>
          {state.step === 'Uninstaller' && <p className="muted">{tr.uninstall.runningHint}</p>}
          <div className="progress indeterminate" role="progressbar" aria-label={tr.uninstall.runningTitle} />
          <p className="muted un-small">{tr.uninstall.runningNote(state.app.name)}</p>
          {state.step === 'Uninstaller' && (
            <div className="ap-actions">
              <button type="button" disabled={busy || !state.sessionId} onClick={() => void run(uninstall.stopWaiting)}>
                {tr.uninstall.stopWaiting}
              </button>
            </div>
          )}
        </div>
      )
      break

    case 'ended':
      body = (
        <div className="panel un-card">
          <h2 ref={heading} tabIndex={-1}>
            {tr.uninstall.endedTitle}
          </h2>
          <p>{(tr.uninstall.ended[state.outcome] ?? tr.uninstall.ended.Failed)(state.app.name)}</p>
          <div className="ap-actions">
            {state.outcome === 'NeedsAdmin' && !elevated && (
              <ElevateButton blocked={elevateBlocked} onElevate={onElevate} className="primary">
                {tr.apps.elevate}
              </ElevateButton>
            )}
            <button type="button" onClick={uninstall.close}>
              {tr.uninstall.backToList}
            </button>
          </div>
        </div>
      )
      break

    case 'unreadable':
      body = (
        <div className="panel un-card">
          <h2 ref={heading} tabIndex={-1}>
            {tr.uninstall.unreadableTitle}
          </h2>
          <p>{tr.uninstall.leftoversUnreadable(state.name)}</p>
          <div className="ap-actions">
            <button type="button" className="primary" disabled={busy} onClick={() => void run(() => uninstall.openPending(state.sessionId, state.name))}>
              {tr.uninstall.retry}
            </button>
            <button type="button" disabled={busy} onClick={uninstall.close}>
              {tr.uninstall.later}
            </button>
          </div>
        </div>
      )
      break

    case 'leftovers': {
      const ids = selection?.key === state.sessionId ? selection.ids : new Set<string>()
      const chosen = state.items.filter((r) => canSelectLeftover(r, elevated) && ids.has(r.id))
      const chosenBytes = chosen.reduce((sum, r) => sum + (r.sizeBytes ?? 0), 0)
      const recycleBytes = chosen.filter(isFileKind).reduce((sum, r) => sum + (r.sizeBytes ?? 0), 0)
      const overBudget = state.budgetBytes !== null && recycleBytes > state.budgetBytes
      const adminLocked = !elevated && state.items.some((r) => r.requiresAdmin)
      const toggle = (id: string) =>
        setSelection({ key: state.sessionId, ids: new Set(ids.has(id) ? [...ids].filter((x) => x !== id) : [...ids, id]) })
      const go = (personalConfirmed: boolean) => {
        setAskPersonal(false)
        void run(() => uninstall.clean(chosen.map((r) => r.id), personalConfirmed))
      }
      body = (
        <>
          <div className="un-head">
            <div>
              <h2 ref={heading} tabIndex={-1}>
                {tr.uninstall.leftoversTitle(state.name)}
              </h2>
              <div className="muted">
                {tr.uninstall.selected(chosen.length, chosenBytes)} · {tr.uninstall.selectedHint}
              </div>
            </div>
            <button
              type="button"
              className="primary"
              disabled={busy || chosen.length === 0}
              onClick={() => (chosen.some((r) => r.isPersonalFolder) ? setAskPersonal(true) : go(false))}
            >
              {tr.uninstall.cleanSelected}
            </button>
          </div>
          {state.rebootPending && (
            <p className="note warn">
              <AlertIcon />
              {tr.uninstall.rebootPending}
            </p>
          )}
          {overBudget && (
            <p className="note warn" role="alert">
              <AlertIcon />
              {tr.clean.binFullWarning(recycleBytes, state.budgetBytes!)}
            </p>
          )}
          {adminLocked && (
            <div className="sg-note">
              <span>{tr.review.adminHint}</span>
              <ElevateButton blocked={elevateBlocked} onElevate={onElevate} className="ghost small">
                {tr.review.restartElevated}
              </ElevateButton>
            </div>
          )}
          {state.items.length === 0 ? (
            <p className="muted">{tr.uninstall.noLeftovers}</p>
          ) : (
            <LeftoverList items={state.items} selected={ids} elevated={elevated} onToggle={toggle} />
          )}
          <div className="ap-actions">
            <button type="button" disabled={busy} onClick={uninstall.close}>
              {tr.uninstall.later}
            </button>
            <button type="button" disabled={busy} title={tr.uninstall.forgetHint} onClick={() => void run(uninstall.dismiss)}>
              {tr.uninstall.forget}
            </button>
          </div>
          {askPersonal && (
            <ConfirmDialog
              title={tr.uninstall.personalConfirmTitle}
              confirmLabel={tr.uninstall.personalConfirm}
              danger
              onConfirm={() => go(true)}
              onCancel={() => setAskPersonal(false)}
            >
              <p>{tr.uninstall.personalConfirmBody}</p>
            </ConfirmDialog>
          )}
        </>
      )
      break
    }

    case 'cleaning':
      body = (
        <div className="panel un-card">
          <h2 ref={heading} tabIndex={-1}>
            {tr.uninstall.cleaningTitle}
          </h2>
          <p className="muted">{tr.clean.progress(state.done, state.total, state.current)}</p>
          <div
            className="progress"
            role="progressbar"
            aria-label={tr.uninstall.cleaningTitle}
            aria-valuemin={0}
            aria-valuemax={state.total}
            aria-valuenow={state.done}
          >
            <div style={{ width: `${state.total > 0 ? (state.done / state.total) * 100 : 0}%` }} />
          </div>
        </div>
      )
      break

    case 'result': {
      const { result } = state
      body = (
        <div className="panel un-card">
          <h2 ref={heading} tabIndex={-1}>
            {tr.uninstall.resultTitle(state.name)}
          </h2>
          <p>
            {result.recycledBytes > 0 && `${tr.uninstall.resultRecycled(result.recycledBytes)} `}
            {tr.uninstall.resultCounts(result.cleaned, result.backedUp)}
          </p>
          {result.skipped.length > 0 && (
            <section aria-labelledby="un-skipped">
              <h3 id="un-skipped" className="skipped-title">
                <AlertIcon />
                {tr.uninstall.skippedTitle(result.skipped.length)}
              </h3>
              <ul className="skipped-list">
                {result.skipped.map((s) => (
                  <li key={s.id}>
                    {tr.clean.skipLine(s.name, tr.clean.skipReasons[s.reason] ?? tr.clean.skipUnknown)}
                    {s.reason === 'too_large' && (
                      <>
                        {' '}
                        <button
                          type="button"
                          className="ghost small"
                          aria-label={tr.actions.forItem(tr.actions.explorer, s.name)}
                          onClick={() =>
                            void run(async () => {
                              await bridge.call('apps.openLeftoverInExplorer', { sessionId: state.sessionId, id: s.id })
                            })
                          }
                        >
                          {tr.actions.explorer}
                        </button>
                      </>
                    )}
                  </li>
                ))}
              </ul>
            </section>
          )}
          {result.kept.length > 0 && (
            <p className="muted">
              {tr.uninstall.keptTitle} {result.kept.map((k) => (k.sizeBytes !== null ? `${k.name} ${formatBytes(k.sizeBytes)}` : k.name)).join(', ')}
            </p>
          )}
          <div className="ap-actions">
            {result.backedUp > 0 && (
              <button type="button" disabled={busy} onClick={() => void run(uninstall.openBackupFolder)}>
                {tr.uninstall.openBackup}
              </button>
            )}
            <button type="button" onClick={uninstall.close}>
              {tr.uninstall.backToList}
            </button>
          </div>
        </div>
      )
      break
    }
  }

  return (
    <div className="un-flow">
      <StepBar current={STEP[state.phase]} />
      {error && (
        <div className="toast error" role="alert">
          <span>{error}</span>
        </div>
      )}
      {body}
    </div>
  )
}
