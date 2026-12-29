import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { AttentionItem, AttentionKind } from '@/api/types'
import { createMemoryHistory } from 'vue-router'
import { createAppRouter } from '@/router'
import { attentionView, someOf } from './attention'

const router = createAppRouter(createMemoryHistory())
const item = (kind: AttentionKind, over: Partial<AttentionItem> = {}): AttentionItem =>
  ({ kind, severity: 'Warning', id: 'id-1', name: 'thing', context: null, message: null, models: null, failing: null, retiresOn: null, expiresAt: null, alert: null, credentialKey: false, ...over })

describe('attentionView', () => {
  beforeEach(() => vi.useFakeTimers({ toFake: ['Date'], now: new Date('2026-11-10T12:00:00Z') }))
  afterEach(() => vi.useRealTimers())

  it.each<[AttentionKind, Partial<AttentionItem>, string, string]>([
    ['CredentialRejected', { name: 'azure-se' }, '/providers?q=azure-se', 'Save a new credential'],
    ['OutOfCredit', {}, '/operations', 'Add credit'],
    ['CircuitOpen', {}, '/operations', 'until the circuit closes'],
    ['ModelsUnlisted', { models: ['a', 'b'], failing: ['chat'] }, '/providers?unlisted=id-1', '2 models are no longer offered by the provider. chat has no working target left.'],
    ['RouteFails', { name: 'fors/chat' }, '/routes/fors%2Fchat', 'every request to the route fails'],
    ['RuleFails', {}, '/routing-rules/id-1', 'every request the rule matches fails'],
    ['EmailFailing', { message: 'RecipientsRefused' }, '/organisation/id-1', 'refused one or more recipients'],
    ['EmailFailing', { id: '00000000-0000-0000-0000-000000000000', message: 'SignInRefused' }, '/settings/email', 'refused the user name or password'],
    ['KeyExpiring', { name: 'Chat app', context: 'Mottagning', expiresAt: '2026-11-12T12:00:00Z' }, '/keys?key=id-1', 'Mottagning stops working 12 Nov 2026, 13:00'],
    ['KeyExpiring', { name: 'Chat app', context: 'Mottagning', expiresAt: '2026-11-12T12:00:00Z' }, '/keys?key=id-1', 'Rotate it or change its date'],
    ['KeyExpiring', { name: 'Chat app', context: 'Mottagning', expiresAt: '2026-11-12T12:00:00Z', credentialKey: true }, '/keys?key=id-1', 'ask a gateway admin to rotate it'],
    ['ModelRetiring', { name: 'gpt-4o', context: 'openai', retiresOn: '2026-12-01' }, '/providers?tab=models&status=retiring&q=gpt-4o', 'openai retires the model 1 Dec 2026'],
    ['ModelRetiring', { name: 'gpt-4', context: 'openai', retiresOn: '2026-11-09' }, '/providers?tab=models&status=retiring&q=gpt-4', 'openai retired the model 9 Nov 2026'],
    ['RuleIgnored', { message: 'Unknown variable.' }, '/routing-rules/id-1', 'does not use this rule. Unknown variable.'],
    ['RuleMissesModel', { models: ['gone'] }, '/routing-rules/id-1', 'uses gone, which does not exist'],
    ['RuleNeedsOwner', {}, '/routing-rules/id-1', 'never applies'],
    ['ModelsUnpriced', { models: ['a', 'b', 'c', 'd'] }, '/providers?tab=models&status=enabled&provider=id-1&price=unpriced', 'The cost of a, b and 2 more is not counted'],
  ])('%s says what it means and links to where it is fixed', (kind, over, path, text) => {
    const view = attentionView(item(kind, over))
    expect(view.body).toContain(text)
    const target = router.resolve(view.to)
    expect(target.name).not.toBe('not-found')
    expect(target.fullPath).toBe(path)
  })

  it('says that a used up budget refuses requests, and only then', () => {
    const alert = { id: 'a', budgetId: 'b', scope: 'Team', scopeName: 'Mottagning', thresholdPercent: 100, spentUsd: 10, limitUsd: 10, spentTokens: null, limitTokens: null } as unknown as AttentionItem['alert']
    expect(attentionView(item('BudgetAlert', { alert, severity: 'Critical' }))).toMatchObject({ tone: 'danger', to: { name: 'budgets' } })
    expect(attentionView(item('BudgetAlert', { alert, severity: 'Critical' })).body).toContain('Requests are refused until')
    expect(attentionView(item('BudgetAlert', { alert })).body).not.toContain('refused')
  })

  it('shortens long lists of names with a count', () => {
    expect([[], ['a'], ['a', 'b'], ['a', 'b', 'c'], ['a', 'b', 'c', 'd']].map((n) => someOf(n))).toEqual(['', 'a', 'a and b', 'a, b and c', 'a, b and 2 more'])
  })
})
