import { tr } from '../../strings/tr'
import type { ChildItem } from './types'

/** Turkish explanation for a protected item, or null when it is not protected. */
export function protectionText(item: ChildItem): string | null {
  if (!item.protection) return null
  const reason = tr.protection[item.protection.reason] ?? tr.protection.unknown
  return item.protection.contains ? tr.item.protectedContains(reason) : reason
}
