import { tr } from '../../strings/tr'
import type { Crumb } from './types'

interface Props {
  crumbs: Crumb[]
  onNavigate: (index: number) => void
}

export default function Breadcrumb({ crumbs, onNavigate }: Props) {
  return (
    <nav className="breadcrumb" aria-label={tr.breadcrumb.label}>
      <ol>
        {crumbs.map((c, i) => (
          <li key={c.path}>
            {i === crumbs.length - 1 ? (
              <span aria-current="page">{c.name}</span>
            ) : (
              <button type="button" className="link" onClick={() => onNavigate(i)}>
                {c.name}
              </button>
            )}
          </li>
        ))}
      </ol>
    </nav>
  )
}
