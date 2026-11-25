import { tr } from '../../strings/tr'
import type { ChildItem } from './types'

export interface ProtectionView {
  /** Turkish explanation shown under the bar. */
  text: string
  /**
   * True when the item (or something inside it) is locked: amber lock style, no add-protection button.
   * False for folder-only Windows rules, whose contents stay free to manage and protect.
   */
  locked: boolean
}

/** How a protected item is presented, or null when it is not protected. */
export function protectionView(item: ChildItem): ProtectionView | null {
  const p = item.protection
  if (!p) return null
  if (p.exact && !p.contains) return { text: tr.protection.exactSystem, locked: false }
  const reason = tr.protection[p.reason] ?? tr.protection.unknown
  return { text: p.contains ? tr.item.protectedContains(reason) : reason, locked: true }
}
