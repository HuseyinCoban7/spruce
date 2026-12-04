import { useEffect, useId, useRef, useState } from 'react'
import { trapTab } from '../../components/focusTrap'
import { ElevateButton } from '../../components/ElevateButton'
import { formatBytes, shortenPath } from '../../format'
import { tr } from '../../strings/tr'
import { CATEGORY_ICON, reasonLine, TONE } from './meta'
import { isSelectable, type Category, type SuggestionItem } from './types'

const longDate = (iso: string) =>
  new Date(iso).toLocaleDateString('tr-TR', { day: 'numeric', month: 'long', year: 'numeric' })

interface Props {
  category: Category
  items: SuggestionItem[]
  selected: ReadonlySet<string>
  onToggle(id: string): void
  onClose(): void
  onOpenInExplorer(item: SuggestionItem): void
  /** Restarts the app elevated (the shell's "Hızlı tarama" flow); without it the admin hint has no button. */
  onElevate?(): void
  /** False outside Program Files (or unknown): the restart button is disabled with the reason (F1). */
  elevateBlocked?: string | null
}

/** Right-hand sheet listing one category's items with their reasons; ticks feed the shared selection. */
export function ReviewPanel({ category, items, selected, onToggle, onClose, onOpenInExplorer, onElevate, elevateBlocked = tr.shell.elevateUnavailable }: Props) {
  const id = useId()
  const sheetRef = useRef<HTMLDivElement>(null)
  const closeRef = useRef<HTMLButtonElement>(null)
  const { title, desc } = tr.suggestions.categories[category]
  const Icon = CATEGORY_ICON[category]
  // Ages are measured once per opening, so lines do not shift while the user ticks items.
  const [now] = useState(() => Date.now())

  // Esc closes from anywhere (focus may sit on a non-focusable spot after a click); focus returns to "İncele".
  useEffect(() => {
    const previous = document.activeElement as HTMLElement | null
    closeRef.current?.focus()
    return () => previous?.focus?.()
  }, [])

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose()
    }
    document.addEventListener('keydown', onKey)
    return () => document.removeEventListener('keydown', onKey)
  }, [onClose])

  // Tickable items first, largest first; locked ones (too large, admin) sink to the end.
  const sorted = [...items].sort((a, b) => Number(isSelectable(b)) - Number(isSelectable(a)) || b.sizeBytes - a.sizeBytes)
  const chosen = items.filter((i) => isSelectable(i) && selected.has(i.id))
  const chosenBytes = chosen.reduce((sum, i) => sum + i.sizeBytes, 0)

  return (
    <div className="sheet-backdrop" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div
        ref={sheetRef}
        className={`sheet ${TONE[category]}`}
        tabIndex={-1}
        role="dialog"
        aria-modal="true"
        aria-labelledby={`${id}-title`}
        aria-describedby={`${id}-desc`}
        onKeyDown={(e) => trapTab(e, sheetRef.current)}
      >
        <header className="sheet-head">
          <span className="cat-tile" aria-hidden="true">
            <Icon />
          </span>
          <div className="sheet-title">
            <h2 id={`${id}-title`}>{title}</h2>
            <p id={`${id}-desc`} className="muted">
              {desc}
            </p>
          </div>
          <button type="button" ref={closeRef} className="icon-btn" aria-label={tr.review.close} onClick={onClose}>
            ✕
          </button>
        </header>

        <ul className="sheet-list">
          {sorted.map((i) => {
            const nameId = `${id}-${i.id}`
            const canSelect = isSelectable(i)
            return (
              <li key={i.id} className={`sg-item${canSelect ? '' : ' locked'}`} aria-labelledby={nameId}>
                <input
                  id={`${nameId}-box`}
                  type="checkbox"
                  className="check"
                  aria-labelledby={nameId}
                  checked={canSelect && selected.has(i.id)}
                  disabled={!canSelect}
                  onChange={() => onToggle(i.id)}
                />
                <div className="sg-main">
                  <label id={nameId} htmlFor={`${nameId}-box`} className="sg-name" title={i.fullPath}>
                    {i.name}
                  </label>
                  <p className="sg-path" title={i.fullPath}>
                    {shortenPath(i.fullPath, 70)}
                  </p>
                  <p className="sg-reason">
                    <span className="sg-dot" aria-hidden="true" />
                    <span>{reasonLine(i, now)}</span>
                  </p>
                  {(i.confidence === 'Suspicious' || i.isPersonal || i.requiresAdmin) && (
                    <p className="sg-tags">
                      {i.confidence === 'Suspicious' && (
                        <span className="tag tag-warn" title={tr.review.suspiciousHint}>
                          {tr.review.suspicious}
                        </span>
                      )}
                      {i.isPersonal && (
                        <span className="tag" title={tr.review.personalHint}>
                          {tr.review.personal}
                        </span>
                      )}
                      {i.requiresAdmin && <span className="tag tag-lock">{tr.review.admin}</span>}
                    </p>
                  )}
                  {i.requiresAdmin && (
                    <div className="sg-note">
                      <span>{tr.review.adminHint}</span>
                      {onElevate && (
                        <ElevateButton blocked={elevateBlocked} onElevate={onElevate} className="ghost small">
                          {tr.review.restartElevated}
                        </ElevateButton>
                      )}
                    </div>
                  )}
                  {i.tooLargeForRecycleBin && (
                    <div className="sg-note">
                      <span>{tr.review.tooLarge}</span>
                      <button
                        type="button"
                        className="ghost small"
                        aria-label={tr.actions.forItem(tr.actions.explorer, i.name)}
                        onClick={() => onOpenInExplorer(i)}
                      >
                        {tr.actions.explorer}
                      </button>
                    </div>
                  )}
                </div>
                <div className="sg-side">
                  <span className="sg-size">{i.sizeUnknown ? tr.review.sizeUnknown : formatBytes(i.sizeBytes)}</span>
                  <span className="sg-date">
                    {i.lastUsedUtc ? tr.review.lastUsed(longDate(i.lastUsedUtc)) : tr.review.lastUsedUnknown}
                  </span>
                </div>
              </li>
            )
          })}
        </ul>

        <footer className="sheet-foot">
          <span>{tr.review.selected(chosen.length, chosenBytes)}</span>
          <button type="button" className="primary" onClick={onClose}>
            {tr.review.done}
          </button>
        </footer>
      </div>
    </div>
  )
}
