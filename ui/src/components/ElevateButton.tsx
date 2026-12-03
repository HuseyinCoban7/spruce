import { useId, type JSX, type ReactNode } from 'react'
import { tr } from '../strings/tr'

/**
 * Every "restart as administrator" entry point. A copy outside Program Files (the development build, an old per-user
 * install) is never elevated (spec §2.5 F1): the button stays, disabled, with the reason next to it.
 */
export function ElevateButton(props: {
  canElevate: boolean
  onElevate(): void
  className?: string
  /** Tooltip while the button works. */
  title?: string
  children: ReactNode
}): JSX.Element {
  const { canElevate, onElevate, className, title, children } = props
  const noteId = useId()
  return (
    <>
      <button
        type="button"
        className={className}
        disabled={!canElevate}
        title={canElevate ? title : tr.shell.elevateUnavailable}
        aria-describedby={canElevate ? undefined : noteId}
        onClick={canElevate ? onElevate : undefined}
      >
        {children}
      </button>
      {!canElevate && (
        <span id={noteId} className="elevate-note">
          {tr.shell.elevateUnavailable}
        </span>
      )}
    </>
  )
}
