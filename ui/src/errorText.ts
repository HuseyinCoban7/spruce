import { BridgeError } from './bridge'
import { tr } from './strings/tr'

/** The Turkish message for a failed host call; an unknown code or a non-bridge error reads as an unexpected one. */
export const errorText = (e: unknown): string => (e instanceof BridgeError && tr.error[e.code]) || tr.error.internal
