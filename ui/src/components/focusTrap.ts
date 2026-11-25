import type { KeyboardEvent } from 'react'

const FOCUSABLE = 'button:not(:disabled), input:not(:disabled), [href], [tabindex]:not([tabindex="-1"])'

/** Keeps Tab / Shift+Tab cycling inside `container` (modal dialogs and sheets). */
export function trapTab(e: KeyboardEvent, container: HTMLElement | null) {
  if (e.key !== 'Tab' || !container) return
  const items = Array.from(container.querySelectorAll<HTMLElement>(FOCUSABLE))
  if (items.length === 0) return
  const first = items[0]
  const last = items[items.length - 1]
  const active = document.activeElement
  if (e.shiftKey ? active === first || !container.contains(active) : active === last) {
    e.preventDefault()
    ;(e.shiftKey ? last : first).focus()
  }
}
