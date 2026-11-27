import { useRef, type KeyboardEvent } from 'react'

export interface SegmentOption<T extends string | number> {
  value: T
  label: string
}

interface Props<T extends string | number> {
  label: string
  options: readonly SegmentOption<T>[]
  /** Checked value; null when none (e.g. state not readable yet). */
  value: T | null
  onChange(value: T): void
  disabled?: boolean
}

/** Segmented radio group with a roving tab stop and arrow-key selection (same pattern as the stale-threshold choice). */
export function Segmented<T extends string | number>({ label, options, value, onChange, disabled }: Props<T>) {
  const radios = useRef<Array<HTMLButtonElement | null>>([])
  const checked = options.findIndex((o) => o.value === value)
  const tabStop = checked < 0 ? 0 : checked

  function onKeyDown(e: KeyboardEvent, index: number) {
    const step = e.key === 'ArrowRight' || e.key === 'ArrowDown' ? 1 : e.key === 'ArrowLeft' || e.key === 'ArrowUp' ? -1 : 0
    if (!step) return
    e.preventDefault()
    const next = (index + step + options.length) % options.length
    radios.current[next]?.focus()
    onChange(options[next].value)
  }

  return (
    <div className="segmented" role="radiogroup" aria-label={label}>
      {options.map((o, i) => (
        <button
          key={o.value}
          ref={(el) => {
            radios.current[i] = el
          }}
          type="button"
          role="radio"
          aria-checked={value === o.value}
          tabIndex={i === tabStop ? 0 : -1}
          disabled={disabled}
          onClick={() => onChange(o.value)}
          onKeyDown={(e) => onKeyDown(e, i)}
        >
          {o.label}
        </button>
      ))}
    </div>
  )
}
