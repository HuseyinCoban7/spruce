import { tr } from '../strings/tr'
import type { AppInfo } from '../types'

/**
 * Why the elevate buttons are disabled, as shown next to them; null when they work. Unknown (app.info not answered or
 * failed): null, the buttons work and the host refuses if it must (R34). Not installed under Program Files (spec §2.5 F1):
 * the not-installed text. An environment that would load foreign code into the elevated copy: its variable's name.
 */
export function elevateBlockedText(info: AppInfo | null): string | null {
  if (!info) return null
  const reason = info.elevateBlocked ?? (info.canElevate === false ? 'notInstalled' : null)
  if (reason === 'notInstalled') return tr.shell.elevateUnavailable
  if (reason === 'unsafeEnvironment')
    return info.elevateBlockedVariable ? tr.shell.elevateUnsafe(info.elevateBlockedVariable) : tr.shell.elevateUnsafeUnknown
  return null
}
