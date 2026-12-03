import { useId, useLayoutEffect, useRef } from 'react'
import { formatBytes } from '../../format'
import { tr } from '../../strings/tr'
import { CATEGORY_ICON, TONE } from './meta'
import { isSelectable, type Category, type SuggestionItem } from './types'

interface Props {
  category: Category
  items: SuggestionItem[]
  selected: ReadonlySet<string>
  onToggleAll(category: Category, select: boolean): void
  onReview(category: Category): void
}

/** One suggestion category: tri-state checkbox over its selectable items, totals and "İncele". */
export function CategoryRow({ category, items, selected, onToggleAll, onReview }: Props) {
  const titleId = useId()
  const boxRef = useRef<HTMLInputElement>(null)
  const { title, desc } = tr.suggestions.categories[category]
  const Icon = CATEGORY_ICON[category]

  const selectable = items.filter(isSelectable)
  const chosen = selectable.filter((i) => selected.has(i.id))
  const all = selectable.length > 0 && chosen.length === selectable.length
  const some = chosen.length > 0 && !all
  const bytes = selectable.reduce((sum, i) => sum + i.sizeBytes, 0)

  // In the commit itself, not after it: the box is never on screen with a stale mixed state (a passive effect ran late
  // under load, and a test reading the box right after the list appeared saw indeterminate=false).
  useLayoutEffect(() => {
    if (boxRef.current) boxRef.current.indeterminate = some
  }, [some])

  return (
    <li className={`cat-row ${TONE[category]}${items.length === 0 ? ' is-empty' : ''}`} aria-labelledby={titleId}>
      <input
        ref={boxRef}
        type="checkbox"
        className="check"
        aria-label={tr.suggestions.selectAll(title)}
        checked={all}
        disabled={selectable.length === 0}
        onChange={() => onToggleAll(category, !all)}
      />
      <span className="cat-tile" aria-hidden="true">
        <Icon />
      </span>
      <div className="cat-text">
        <h3 id={titleId}>{title}</h3>
        <p className="cat-desc">{desc}</p>
        <p className="cat-meta">
          {items.length === 0
            ? tr.suggestions.emptyCategory
            : `${tr.suggestions.itemCount(items.length)} · ${tr.suggestions.selectedOf(chosen.length)}`}
        </p>
      </div>
      <div className="cat-side">
        <span className="cat-size">{formatBytes(bytes)}</span>
        <button
          type="button"
          className="ghost"
          aria-label={tr.suggestions.reviewFor(title)}
          disabled={items.length === 0}
          onClick={() => onReview(category)}
        >
          {tr.suggestions.review}
        </button>
      </div>
    </li>
  )
}
