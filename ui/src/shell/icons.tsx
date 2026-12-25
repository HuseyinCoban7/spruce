// Small decorative line icons (16 px, currentColor). Always aria-hidden: the label next to them names the control.
import type { ReactNode } from 'react'

function Icon({ children }: { children: ReactNode }) {
  return (
    <svg
      className="icon"
      viewBox="0 0 16 16"
      width="16"
      height="16"
      fill="none"
      stroke="currentColor"
      strokeWidth="1.5"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      focusable="false"
    >
      {children}
    </svg>
  )
}

export const SparkleIcon = () => (
  <Icon>
    <path d="M7 1.8 8.3 5.7 12.2 7 8.3 8.3 7 12.2 5.7 8.3 1.8 7 5.7 5.7Z" fill="currentColor" fillOpacity=".18" />
    <path d="M12.6 10.6v3.2M11 12.2h3.2" />
  </Icon>
)

export const DonutIcon = () => (
  <Icon>
    <circle cx="8" cy="8" r="5.8" />
    <path d="M8 2.2A5.8 5.8 0 0 1 13.8 8H8Z" fill="currentColor" fillOpacity=".35" />
    <circle cx="8" cy="8" r="2" />
  </Icon>
)

export const GearIcon = () => (
  <Icon>
    <circle cx="8" cy="8" r="2.2" />
    <path d="M8 1.6v1.8M8 12.6v1.8M1.6 8h1.8M12.6 8h1.8M3.5 3.5l1.3 1.3M11.2 11.2l1.3 1.3M3.5 12.5l1.3-1.3M11.2 4.8l1.3-1.3" />
  </Icon>
)

export const BoltIcon = () => (
  <Icon>
    <path d="M9 1.5 3.5 9h4L7 14.5 12.5 7h-4Z" fill="currentColor" fillOpacity=".2" />
  </Icon>
)

export const CheckIcon = () => (
  <Icon>
    <path d="M3.5 8.4 6.6 11.3 12.5 4.9" />
  </Icon>
)

export const CloseIcon = () => (
  <Icon>
    <path d="M4 4l8 8M12 4l-8 8" />
  </Icon>
)

export const LockIcon = () => (
  <Icon>
    <rect x="3.4" y="7" width="9.2" height="6.6" rx="1.4" fill="currentColor" fillOpacity=".18" />
    <path d="M5.4 7V5a2.6 2.6 0 0 1 5.2 0v2" />
  </Icon>
)

// Needs administrator rights (Windows marks this with a shield too).
export const ShieldIcon = () => (
  <Icon>
    <path d="M8 1.8 13 3.6v4c0 3-2 5.4-5 6.6-3-1.2-5-3.6-5-6.6v-4Z" fill="currentColor" fillOpacity=".14" />
  </Icon>
)

export const AlertIcon = () => (
  <Icon>
    <path d="M8 2 14.5 13.5h-13Z" />
    <path d="M8 6.5v3M8 11.6v.1" />
  </Icon>
)

// Suggestion categories: leftovers (an open box), caches (circular arrows), old files (clock), Recycle Bin.
export const ResidueIcon = () => (
  <Icon>
    <path d="M2.5 5.5 8 3l5.5 2.5v5L8 13l-5.5-2.5Z" fill="currentColor" fillOpacity=".14" />
    <path d="M2.5 5.5 8 8l5.5-2.5M8 8v5" />
  </Icon>
)

export const CacheIcon = () => (
  <Icon>
    <path d="M12.8 6.2A5 5 0 0 0 3.6 5.1M3.2 9.8a5 5 0 0 0 9.2 1.1" />
    <path d="M3.4 2.6v2.7h2.7M12.6 13.4v-2.7H9.9" />
  </Icon>
)

export const ClockIcon = () => (
  <Icon>
    <circle cx="8" cy="8" r="5.8" fill="currentColor" fillOpacity=".12" />
    <path d="M8 4.8V8l2.2 1.4" />
  </Icon>
)

export const TrashIcon = () => (
  <Icon>
    <path d="M2.8 4.3h10.4M6.3 4.3V2.8h3.4v1.5" />
    <path d="M4 4.3l.7 9h6.6l.7-9" fill="currentColor" fillOpacity=".12" />
    <path d="M6.6 6.8v4.2M9.4 6.8v4.2" />
  </Icon>
)

export const FolderIcon = () => (
  <Icon>
    <path d="M2 4.2c0-.6.4-1 1-1h3l1.3 1.4H13c.6 0 1 .4 1 1v6.2c0 .6-.4 1-1 1H3c-.6 0-1-.4-1-1Z" />
  </Icon>
)

export const AppsIcon = () => (
  <Icon>
    <rect x="2.4" y="2.4" width="4.6" height="4.6" rx="1.2" fill="currentColor" fillOpacity=".25" />
    <rect x="9" y="2.4" width="4.6" height="4.6" rx="1.2" />
    <rect x="2.4" y="9" width="4.6" height="4.6" rx="1.2" />
    <rect x="9" y="9" width="4.6" height="4.6" rx="1.2" />
  </Icon>
)
