import type { ReactNode } from 'react'

interface Props {
  title?: ReactNode
  actions?: ReactNode
  className?: string
  children: ReactNode
  'aria-label'?: string
}

/** Panel surface with an optional heading row (title left, actions right). */
export function Card({ title, actions, className, children, 'aria-label': ariaLabel }: Props) {
  return (
    <section className={className ? `card ${className}` : 'card'} aria-label={ariaLabel}>
      {(title || actions) && (
        <div className="card-head">
          {title && <h2>{title}</h2>}
          {actions && <div className="card-actions">{actions}</div>}
        </div>
      )}
      {children}
    </section>
  )
}
