import type { ReactNode } from 'react'
import { AlertIcon } from '../shell/icons'

/**
 * Friendly placeholder for a list or screen with nothing to show. With tone "error" it is a failure:
 * an alert (announced at once) with a warning icon and a danger-tinted border.
 */
export function EmptyState({
  icon,
  title,
  text,
  action,
  tone = 'neutral',
}: {
  icon?: ReactNode
  title: string
  text?: string
  action?: ReactNode
  tone?: 'neutral' | 'error'
}) {
  const error = tone === 'error'
  const shown = icon ?? (error ? <AlertIcon /> : null)
  return (
    <div className={error ? 'empty-state error' : 'empty-state'} role={error ? 'alert' : 'status'}>
      {shown && <div className="empty-icon">{shown}</div>}
      <p className="empty-title">{title}</p>
      {text && <p className="empty-text">{text}</p>}
      {action && <div className="empty-action">{action}</div>}
    </div>
  )
}
