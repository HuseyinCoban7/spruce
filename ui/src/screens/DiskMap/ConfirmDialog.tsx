import { useEffect, useRef } from 'react'
import { tr } from '../../strings/tr'

interface Props {
  name: string
  sizeBytes: number
  personal: boolean
  onConfirm: () => void
  onCancel: () => void
}

export default function ConfirmDialog({ name, sizeBytes, personal, onConfirm, onCancel }: Props) {
  const okRef = useRef<HTMLButtonElement>(null)
  const cancelRef = useRef<HTMLButtonElement>(null)

  // Safe default: focus starts on "Vazgeç", so Enter cancels; confirming needs a deliberate choice.
  useEffect(() => {
    cancelRef.current?.focus()
  }, [])

  function onKeyDown(e: React.KeyboardEvent) {
    if (e.key === 'Escape') {
      e.stopPropagation()
      onCancel()
    } else if (e.key === 'Tab') {
      // Two focusable controls: keep focus trapped inside the modal.
      e.preventDefault()
      const next = document.activeElement === okRef.current ? cancelRef.current : okRef.current
      next?.focus()
    }
  }

  return (
    <div className="backdrop">
      <div
        className="dialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby="confirm-title"
        aria-describedby="confirm-body"
        onKeyDown={onKeyDown}
      >
        <h2 id="confirm-title">{tr.confirm.title}</h2>
        <div id="confirm-body">
          <p>{tr.confirm.body(name, sizeBytes)}</p>
          {personal && <p className="warning">{tr.confirm.personal}</p>}
        </div>
        <div className="dialog-actions">
          <button type="button" ref={cancelRef} onClick={onCancel}>
            {tr.confirm.cancel}
          </button>
          <button type="button" ref={okRef} className="primary" onClick={onConfirm}>
            {tr.confirm.ok}
          </button>
        </div>
      </div>
    </div>
  )
}
