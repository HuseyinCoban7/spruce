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

export const AlertIcon = () => (
  <Icon>
    <path d="M8 2 14.5 13.5h-13Z" />
    <path d="M8 6.5v3M8 11.6v.1" />
  </Icon>
)
