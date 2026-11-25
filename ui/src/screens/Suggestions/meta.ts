// Presentation data shared by the Suggestions components: category icon and tone, and the reason line.
import type { JSX } from 'react'
import { CacheIcon, ClockIcon, ResidueIcon } from '../../shell/icons'
import { tr } from '../../strings/tr'
import type { Category, SuggestionItem } from './types'

export const CATEGORY_ICON: Record<Category, () => JSX.Element> = {
  Leftovers: ResidueIcon,
  Caches: CacheIcon,
  StaleFiles: ClockIcon,
}

/** CSS tone class per category: purple leftovers, teal caches, amber old files. */
export const TONE: Record<Category, string> = { Leftovers: 'tone-residue', Caches: 'tone-cache', StaleFiles: 'tone-old' }

const DAY = 86_400_000
const MONTH_DAYS = 30.44

function age(iso: string | null, now: number) {
  if (!iso) return null
  const t = Date.parse(iso)
  if (Number.isNaN(t)) return null
  const days = Math.max(0, Math.floor((now - t) / DAY))
  return { days, months: Math.floor(days / MONTH_DAYS) }
}

/** The "why" line of a suggestion, e.g. "Postman artık kurulu değil · 14 aydır değişmedi". */
export function reasonLine(i: SuggestionItem, now = Date.now()): string {
  const a = age(i.lastUsedUtc, now)
  switch (i.reason) {
    case 'NotInstalled':
      return a ? tr.reason.notInstalled(i.name, Math.max(1, a.months)) : tr.reason.notInstalledNoDate(i.name)
    case 'TempOld':
      return a ? tr.reason.tempOld(a.days) : tr.reason.tempOldNoDate
    case 'StaleFile':
      return a ? tr.reason.staleFile(tr.reason.span(a.months, a.days)) : tr.reason.staleFileNoDate
    case 'NpmCache':
    case 'PipCache':
      return tr.reason.redownloadable
    case 'GradleDistUnused':
    case 'GradleCacheUnused':
    case 'MavenUnused':
      return a ? tr.reason.unusedVersion(a.days) : tr.reason.unusedVersionNoDate
    case 'WindowsTemp':
      return tr.reason.windowsTemp
    default:
      return ''
  }
}
