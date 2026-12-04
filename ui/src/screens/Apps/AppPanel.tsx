import { useEffect, useRef } from 'react'
import { ElevateButton } from '../../components/ElevateButton'
import { ageOf, formatBytes, shortDate } from '../../format'
import { tr } from '../../strings/tr'
import { AppIcon } from './AppList'
import { knownSize, type AppRow } from './types'

function Row({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className="ap-kv">
      <dt>{label}</dt>
      <dd>{children}</dd>
    </div>
  )
}

export function AppPanel(props: {
  app: AppRow | null
  icon?: string
  elevated: boolean
  /** False outside Program Files: the elevate button is disabled with the reason (F1). */
  elevateBlocked: string | null
  now: Date
  onBack(): void
  onUninstall(app: AppRow): void
  onElevate(): void
  onOpen(app: AppRow): void
}) {
  const { app, icon, elevated, elevateBlocked, now, onBack, onUninstall, onElevate, onOpen } = props
  const heading = useRef<HTMLHeadingElement>(null)
  const appId = app?.id
  const size = app ? knownSize(app) : null
  // In the narrow layout the panel covers the list: move focus into it when a program is opened.
  useEffect(() => {
    if (appId && window.matchMedia?.('(max-width: 900px)').matches) heading.current?.focus()
  }, [appId])

  return (
    <aside
      className={`ap-panel${app ? '' : ' empty'}`}
      aria-label={tr.apps.panelLabel}
      onKeyDown={(e) => {
        if (e.key === 'Escape' && app) onBack()
      }}
    >
      <button type="button" className="ap-back" onClick={onBack}>
        {tr.apps.back}
      </button>
      {!app ? (
        <p className="muted">{tr.apps.panelEmpty}</p>
      ) : (
        <>
          <div className="ap-head">
            <AppIcon name={app.name} src={icon} large />
            <div>
              <h2 ref={heading} tabIndex={-1}>
                {app.name}
              </h2>
              <div className="muted">{app.publisher ?? tr.apps.unknownPublisher}</div>
            </div>
          </div>

          <dl className="ap-facts">
            <Row label={tr.apps.size}>
              {size === null ? (
                <span className="muted">{tr.apps.sizeSource.Unknown}</span>
              ) : (
                <>
                  <b>{formatBytes(size)}</b> <span className="muted ap-note">{tr.apps.sizeSource[app.sizeSource]}</span>
                </>
              )}
            </Row>
            <Row label={tr.apps.lastUsed}>{app.lastUsedOn ? tr.apps.age(ageOf(app.lastUsedOn, now)) : tr.apps.unknown}</Row>
            <Row label={tr.apps.installedOn}>{app.installedOn ? shortDate(app.installedOn) : tr.apps.unknown}</Row>
            <Row label={tr.apps.version}>{app.version ?? tr.apps.unknown}</Row>
            <Row label={tr.apps.location}>
              <span className="ap-path">{app.installFolder ?? tr.apps.unknown}</span>
            </Row>
            <Row label={tr.apps.installKindLabel}>{tr.apps.installKind[app.kind === 'Store' ? 'Store' : app.scope]}</Row>
          </dl>

          {app.alsoRegisteredAs.length > 0 && (
            <div className="ap-also">
              <div id="ap-also-label">{tr.apps.alsoRegisteredAs}</div>
              <ul aria-labelledby="ap-also-label">
                {app.alsoRegisteredAs.map((s, i) => (
                  <li key={i}>
                    {s.name}
                    {s.kind === 'Store' && <span className="muted"> · {tr.apps.tagStore}</span>}
                  </li>
                ))}
              </ul>
            </div>
          )}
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
              <div>{tr.apps.protectedHint}</div>
            </div>
          )}
          {app.olderVersion && <p className="muted">{tr.apps.olderVersionHint}</p>}

          <div className="ap-actions">
            {app.canUninstall ? (
              <button type="button" className="ap-uninstall" onClick={() => onUninstall(app)}>
                {tr.apps.uninstall}
              </button>
            ) : app.blockedReason === 'NeedsAdmin' && !elevated ? (
              <ElevateButton blocked={elevateBlocked} onElevate={onElevate} className="primary">
                {tr.apps.elevate}
              </ElevateButton>
            ) : null}
            {app.installFolder && (
              <button type="button" onClick={() => onOpen(app)}>
                {tr.apps.openInExplorer}
              </button>
            )}
          </div>
          {app.canUninstall ? (
            <p className="muted ap-hint">{tr.apps.uninstallHint}</p>
          ) : app.blockedReason ? (
            <p className="muted ap-hint">
              {app.blockedReason === 'NeedsAdmin' && !elevated ? tr.apps.elevateHint : tr.apps.blocked[app.blockedReason]}
            </p>
          ) : null}
        </>
      )}
    </aside>
  )
}
