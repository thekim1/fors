import type { KeyRotationMode, VirtualKey } from '@/api/types'
import { toIsoDate } from './format'

/** An active key that expires within this many days is marked in the list. */
export const EXPIRING_SOON_DAYS = 14
/** A key nobody has used for this many days can probably be revoked. */
export const UNUSED_DAYS = 90
const DAY = 86_400_000

/** How long each rotation mode keeps the old key working, as the server does (KeyRotation.GracePeriod). */
export const OVERLAP_MS: Record<KeyRotationMode, number> = { RevokeImmediately: 0, Grace24Hours: DAY, Grace7Days: 7 * DAY }

/** When the key stops working by itself: its expiry, or the end of its grace period when that is earlier. Null = it does not. */
export function endsAt(key: Pick<VirtualKey, 'status' | 'expiresAt' | 'graceUntil'>): string | null {
  if (key.status === 'Revoked') return null
  const ends = [key.expiresAt, key.graceUntil].filter((x): x is string => !!x)
  return ends.sort((a, b) => Date.parse(a) - Date.parse(b))[0] ?? null
}

/** Active keys only: one in its grace period already has a replacement. */
export function expiresSoon(key: Pick<VirtualKey, 'status' | 'expiresAt'>, now: number = Date.now()): boolean {
  return key.status === 'Active' && !!key.expiresAt && Date.parse(key.expiresAt) - now <= EXPIRING_SOON_DAYS * DAY
}

/** A working key without a request for 90 days; a key never used counts from when it was created. */
export function isUnused(key: Pick<VirtualKey, 'status' | 'lastUsedAt' | 'createdAt'>, now: number = Date.now()): boolean {
  return key.status === 'Active' && now - Date.parse(key.lastUsedAt ?? key.createdAt) >= UNUSED_DAYS * DAY
}

/** The date (yyyy-mm-dd) suggested for a rotated key: as long from now as the old key was valid for. */
export function suggestedExpiry(key: Pick<VirtualKey, 'createdAt' | 'expiresAt'>, now: number = Date.now()): string {
  if (!key.expiresAt) return ''
  const days = Math.max(1, Math.round((Date.parse(key.expiresAt) - Date.parse(key.createdAt)) / DAY))
  return toIsoDate(new Date(now + days * DAY))
}
