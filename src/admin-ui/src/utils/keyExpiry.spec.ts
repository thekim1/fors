import { describe, expect, it } from 'vitest'
import { endsAt, expiresSoon, isUnused, suggestedExpiry } from './keyExpiry'

const NOW = Date.parse('2026-11-10T12:00:00Z')
const key = (over: object = {}) => ({ status: 'Active' as const, createdAt: '2025-11-10T12:00:00Z', expiresAt: null, graceUntil: null, lastUsedAt: null, ...over })

describe('keyExpiry', () => {
  it('ends at the earlier of the expiry and the grace period, and never for a revoked key', () => {
    expect(endsAt(key())).toBeNull()
    expect(endsAt(key({ expiresAt: '2026-11-12T00:00:00Z' }))).toBe('2026-11-12T00:00:00Z')
    expect(endsAt(key({ status: 'InGracePeriod', expiresAt: '2026-11-12T00:00:00Z', graceUntil: '2026-11-11T00:00:00Z' }))).toBe('2026-11-11T00:00:00Z')
    expect(endsAt(key({ status: 'InGracePeriod', expiresAt: '2026-11-12T00:00:00Z', graceUntil: '2026-11-17T00:00:00Z' }))).toBe('2026-11-12T00:00:00Z')
    expect(endsAt(key({ status: 'Revoked', expiresAt: '2026-11-12T00:00:00Z' }))).toBeNull()
  })

  it('expires soon from 14 days before, only while it is active', () => {
    expect(expiresSoon(key({ expiresAt: '2026-11-24T12:00:00Z' }), NOW)).toBe(true)
    expect(expiresSoon(key({ expiresAt: '2026-11-24T12:01:00Z' }), NOW)).toBe(false)
    expect(expiresSoon(key(), NOW)).toBe(false)
    expect(expiresSoon(key({ status: 'InGracePeriod', expiresAt: '2026-11-11T12:00:00Z' }), NOW)).toBe(false)
  })

  it('is unused after 90 days without a request, counted from its creation when it never had one', () => {
    expect(isUnused(key({ lastUsedAt: '2026-08-12T12:00:00Z' }), NOW)).toBe(true)
    expect(isUnused(key({ lastUsedAt: '2026-08-12T12:01:00Z' }), NOW)).toBe(false)
    expect(isUnused(key(), NOW)).toBe(true)
    expect(isUnused(key({ createdAt: '2026-11-01T12:00:00Z' }), NOW)).toBe(false)
    expect(isUnused(key({ status: 'Revoked' }), NOW)).toBe(false)
  })

  it('suggests as long an expiry as the old key had, at least a day', () => {
    expect(suggestedExpiry(key({ expiresAt: '2026-11-11T12:00:00Z' }), NOW)).toBe('2027-11-11') // 366 days
    expect(suggestedExpiry(key({ createdAt: '2026-11-10T11:00:00Z', expiresAt: '2026-11-10T13:00:00Z' }), NOW)).toBe('2026-11-11')
    expect(suggestedExpiry(key(), NOW)).toBe('')
  })
})
