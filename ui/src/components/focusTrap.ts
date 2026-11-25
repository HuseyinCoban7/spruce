import type { KeyboardEvent } from 'react'

const FOCUSABLE = 'button:not(:disabled), input:not(:disabled), [href], [tabindex]:not([tabindex="-1"])'

/** Keeps Tab / Shift+Tab cycling inside `container` (modal dialogs and sheets). */
export function trapTab(e: KeyboardEvent, container: HTMLElement | null) {
  if (e.key !== 'Tab' || !container) return
  // Walk every element and test it, so the list is in document order whatever the selector engine returns.
  const items = Array.from(container.querySelectorAll<HTMLElement>('*')).filter((el) => el.matches(FOCUSABLE))
  if (items.length === 0) return
  const first = items[0]
  const last = items[items.length - 1]
  const active = document.activeElement
  // Focus on the container itself (tabIndex -1, e.g. after a click on its padding) or outside it also wraps.
  const astray = active === container || !container.contains(active)
  if (e.shiftKey ? active === first || astray : active === last || astray) {
    e.preventDefault()
    ;(e.shiftKey ? last : first).focus()
  }
}
