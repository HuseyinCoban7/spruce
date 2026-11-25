import { useEffect, useId, useRef, type KeyboardEvent, type ReactNode } from 'react'
import { tr } from '../strings/tr'
import { trapTab } from './focusTrap'

interface Props {
  title: string
  /** Body of the dialog; also its accessible description. */
  children: ReactNode
  confirmLabel: string
  confirmDisabled?: boolean
  /** Red confirm button for permanent actions. */
  danger?: boolean
  onConfirm: () => void
  onCancel: () => void
}

/** Modal confirmation. Focus starts on "Vazgeç", so Enter cancels; confirming needs a deliberate choice. */
export function ConfirmDialog({ title, children, confirmLabel, confirmDisabled, danger, onConfirm, onCancel }: Props) {
  const id = useId()
  const dialogRef = useRef<HTMLDivElement>(null)
  const cancelRef = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    const previous = document.activeElement as HTMLElement | null
    cancelRef.current?.focus()
    // Give focus back to whatever opened the dialog.
    return () => previous?.focus?.()
  }, [])

  function onKeyDown(e: KeyboardEvent) {
    if (e.key === 'Escape') {
      e.stopPropagation()
      onCancel()
    } else {
      trapTab(e, dialogRef.current)
    }
  }

  return (
    <div className="backdrop">
      <div
        ref={dialogRef}
        className="dialog"
        tabIndex={-1}
        role="dialog"
        aria-modal="true"
        aria-labelledby={`${id}-title`}
        aria-describedby={`${id}-body`}
        onKeyDown={onKeyDown}
      >
        <h2 id={`${id}-title`}>{title}</h2>
        <div id={`${id}-body`} className="dialog-body">
          {children}
        </div>
        <div className="dialog-actions">
          <button type="button" ref={cancelRef} onClick={onCancel}>
            {tr.confirm.cancel}
          </button>
          <button
            type="button"
            className={danger ? 'primary danger-fill' : 'primary'}
            disabled={confirmDisabled}
            onClick={onConfirm}
          >
            {confirmLabel}
          </button>
        </div>
      </div>
    </div>
  )
}
