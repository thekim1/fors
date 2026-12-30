import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { Integration, VirtualKey } from '@/api/types'
import { changedSettings, fromKeyDraft, keyErrors, roleOf, toKeyDraft, type KeyDraft } from './keyDraft'

const key = {
  id: 'k1', teamId: 't1', name: 'Chat', description: 'For chat', isEnabled: false, allowedModels: ['a'], allowedProviders: ['p'], allowedResidencies: ['Eu'],
  allowedIpRanges: ['203.0.113.0/24'], piiPolicy: 'Block', contentGuardPolicy: 'Block', attachmentPolicy: 'None', allowProviderTools: true, allowProviderStorage: true,
  requireMaxResidency: true, requestsPerMinute: 10, tokensPerMinute: 1, maxConcurrentRequests: 2, requestPolicy: { maxOutputTokens: 500 }, expiresAt: null,
  integrationId: 'i1', integrationRole: 'Credential', integrationScopes: ['usage.read'],
} as unknown as VirtualKey

const valid = (change: Partial<KeyDraft> = {}): KeyDraft => ({ ...toKeyDraft(null), teamId: 't1', name: 'App', ...change })
const asNew = { existing: false, credentialOf: null, chosenModels: [], canPickProviders: true, assigned: false }
const wrong = (draft: KeyDraft, as: Partial<typeof asNew> | { credentialOf: Integration } = {}) =>
  Object.fromEntries(Object.entries(keyErrors(draft, { ...asNew, ...as })).filter(([, message]) => message))

describe('a key as the form edits it', () => {
  it('sends a key back as it was', () => {
    const { name, description, allowedModels, allowedResidencies, allowedIpRanges, piiPolicy, contentGuardPolicy, attachmentPolicy, allowProviderTools, allowProviderStorage, requireMaxResidency, requestsPerMinute, tokensPerMinute, maxConcurrentRequests, expiresAt } = key
    expect(fromKeyDraft(toKeyDraft(key), ['a'], { maxOutputTokens: 500 })).toEqual({
      name, description, allowedModels, allowedResidencies, allowedIpRanges, piiPolicy, contentGuardPolicy, attachmentPolicy, allowProviderTools, allowProviderStorage,
      requireMaxResidency, requestsPerMinute, tokensPerMinute, maxConcurrentRequests, expiresAt, requestPolicy: { maxOutputTokens: 500 },
    })
  })

  it('never sends chosen models while all are allowed', () => {
    expect(fromKeyDraft(valid({ allowAll: true, models: ['a'] }), ['a'], {}).allowedModels).toEqual([])
  })

  it('gives a copy its own name and does not share lists with the key', () => {
    const draft = toKeyDraft(key, true)
    expect(draft.name).toBe('Chat (copy)')
    draft.models.push('b')
    expect(key.allowedModels).toEqual(['a'])
  })

  it('takes the part in an integration from the key once it exists', () => {
    expect(roleOf(valid(), null)).toBe('None')
    expect(roleOf(valid({ integrationRole: 'Credential' }), null)).toBe('None') // no integration chosen
    expect(roleOf(valid({ integrationId: 'i1', integrationRole: 'Credential' }), null)).toBe('Credential')
    expect(roleOf(valid({ integrationId: 'i1', integrationRole: 'Assigned' }), key)).toBe('Credential')
  })
})

describe('what is wrong with it', () => {
  beforeEach(() => vi.useFakeTimers({ now: new Date('2026-12-23T12:00:00Z') }))
  afterEach(() => vi.useRealTimers())

  it('accepts a new key with a team and a name', () => expect(wrong(valid())).toEqual({}))

  it.each<[Partial<KeyDraft>, string]>([
    [{ teamId: '' }, 'teamId'],
    [{ name: ' ' }, 'name'],
    [{ allowAll: false }, 'allowedModels'],
    [{ allProviders: false }, 'allowedProviders'],
    [{ addresses: '10.20.1.5/16' }, 'allowedIpRanges'],
    [{ requestsPerMinute: '0' }, 'requestsPerMinute'],
    [{ tokensPerMinute: '1.5' }, 'tokensPerMinute'],
    [{ maxConcurrentRequests: 'x' }, 'maxConcurrentRequests'],
    [{ expiresAt: '2026-12-22' }, 'expiresAt'],
  ])('refuses %o', (change, field) => expect(Object.keys(wrong(valid(change)))).toEqual([field]))

  it('accepts a key that expires today', () => expect(wrong(valid({ expiresAt: '2026-12-23' }))).toEqual({}))

  it('does not ask for providers from someone who cannot see them', () =>
    expect(wrong(valid({ allProviders: false }), { canPickProviders: false })).toEqual({}))

  it('keeps a new credential key in the integration’s owner team', () => {
    const credentialOf = { ownerTeamId: 't2', ownerTeamName: 'Owners' } as Integration
    expect(wrong(valid(), { credentialOf }).teamId).toContain('owner team (Owners)')
    expect(wrong(valid({ teamId: 't2' }), { credentialOf })).toEqual({})
  })
})

describe('changedSettings', () => {
  it('has nothing to say about a new key', () => expect(changedSettings(toKeyDraft(null), 'None', null)).toMatch(/^Default settings/))

  it('names every setting that differs', () => {
    const text = changedSettings(toKeyDraft(key), 'Credential', 'Källa')
    for (const part of ['description', 'used through Källa', 'EU', 'residency header required', 'PII policy', 'content guard', 'attached files', 'provider tools allowed',
      'provider storage allowed', 'only p', '1 client address', '10 requests per minute', '1 token per minute', '2 requests at once', 'request policy']) expect(text).toContain(part)
  })

  it('leaves out client addresses, which an assigned key does not have', () => {
    expect(changedSettings(toKeyDraft(key), 'Assigned', 'Källa')).not.toContain('client address')
    expect(wrong(valid({ addresses: 'nonsense' })).allowedIpRanges).toBeTruthy()
    expect(wrong(valid({ addresses: 'nonsense' }), { assigned: true })).toEqual({})
  })
})
