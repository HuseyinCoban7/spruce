import type { JSX } from 'react'
import type { AppInfo } from '../types'
import { ElevateButton } from '../components/ElevateButton'
import { elevateBlockedText } from '../components/elevateBlocked'
import { tr } from '../strings/tr'
import { AppsIcon, BoltIcon, ClockIcon, DonutIcon, GearIcon, SparkleIcon } from './icons'

export type Screen = 'suggestions' | 'diskmap' | 'apps' | 'history' | 'settings'

const ITEMS: Array<{ id: Screen; label: string; icon: () => JSX.Element }> = [
  { id: 'suggestions', label: tr.nav.suggestions, icon: SparkleIcon },
  { id: 'diskmap', label: tr.nav.diskMap, icon: DonutIcon },
  { id: 'apps', label: tr.nav.apps, icon: AppsIcon },
  { id: 'history', label: tr.nav.history, icon: ClockIcon },
  { id: 'settings', label: tr.nav.settings, icon: GearIcon },
]

const LOGO = `${import.meta.env.BASE_URL}logo.svg`

export function Sidebar(props: {
  screen: Screen
  onNavigate(s: Screen): void
  info: AppInfo | null
  onElevate(): void
}): JSX.Element {
  const { screen, onNavigate, info, onElevate } = props
  const used = info ? Math.max(0, info.totalBytes - info.freeBytes) : 0
  const pct = info && info.totalBytes > 0 ? Math.min(100, Math.round((used / info.totalBytes) * 100)) : 0

  return (
    <aside className="sidebar">
      <div className="brand">
        <img src={LOGO} width={22} height={22} alt="" />
        <span className="nav-label">{tr.app.title}</span>
      </div>

      <nav aria-label={tr.nav.label}>
        <ul className="nav-list">
          {ITEMS.map(({ id, label, icon: Glyph }) => (
            <li key={id}>
              <button
                type="button"
                className={`nav-item nav-${id}`}
                aria-current={screen === id ? 'page' : undefined}
                onClick={() => onNavigate(id)}
              >
                <span className="nav-icon">
                  <Glyph />
                </span>
                <span className="nav-label">{label}</span>
              </button>
            </li>
          ))}
        </ul>
      </nav>

      <div className="sidebar-foot">
        {info ? (
          <div className="drive">
            <span className="drive-text">{tr.shell.usage(info.volume, used, info.totalBytes)}</span>
            <div
              className="drive-bar"
              role="progressbar"
              aria-label={tr.shell.usageLabel}
              aria-valuemin={0}
              aria-valuemax={100}
              aria-valuenow={pct}
              aria-valuetext={tr.shell.usage(info.volume, used, info.totalBytes)}
            >
              <div style={{ width: `${pct}%` }} />
            </div>
          </div>
        ) : (
          <span className="drive-text">{tr.shell.infoLoading}</span>
        )}
        {info && !info.isElevated && (
          <ElevateButton blocked={elevateBlockedText(info)} onElevate={onElevate} className="elevate" title={tr.shell.elevateHint}>
            <BoltIcon />
            <span className="nav-label">{tr.shell.elevate}</span>
          </ElevateButton>
        )}
      </div>
    </aside>
  )
}
