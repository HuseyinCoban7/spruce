import { useId, type JSX, type ReactNode } from 'react'

/**
 * Every "restart as administrator" entry point. When the relaunch is not allowed (<code>blocked</code>: a copy outside
 * Program Files, or an unsafe environment) the button stays, disabled, with the reason next to it.
 */
export function ElevateButton(props: {
  /** The reason the button is disabled (see elevateBlockedText); null: it works. */
  blocked: string | null
  onElevate(): void
  className?: string
  /** Tooltip while the button works. */
  title?: string
  children: ReactNode
}): JSX.Element {
  const { blocked, onElevate, className, title, children } = props
  const noteId = useId()
  return (
    <>
      <button
        type="button"
        className={className}
        disabled={blocked !== null}
        title={blocked ?? title}
        aria-describedby={blocked === null ? undefined : noteId}
        onClick={blocked === null ? onElevate : undefined}
      >
        {children}
      </button>
      {blocked !== null && (
        <span id={noteId} className="elevate-note">
          {blocked}
        </span>
      )}
    </>
  )
}
