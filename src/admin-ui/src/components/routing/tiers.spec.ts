import { describe, expect, it } from 'vitest'
import type { OpsProviderHealth, Route, TargetProblem } from '@/api/types'
import { buildTiers, landingTiers, routeHasNoWorkingTarget, routeHasUnhealthyTarget, targetStatus } from './tiers'

const route = (problems: (TargetProblem | null)[], isEnabled = true): Route => ({
  id: 'r', version: 1, name: 'fors/chat', description: null, kind: 'Chat', isEnabled,
  targets: problems.map((problem, i) => ({ modelId: `m${i}`, modelName: `m${i}`, providerName: 'openai', residency: 'Eu', priority: i, weight: 1, problem })),
})
const healthy = new Map([['openai', { name: 'openai', isEnabled: true, isDrained: false, circuitState: 'Closed' } as OpsProviderHealth]])

describe('what a route says about its targets', () => {
  it('names a disabled model although its provider is healthy', () => {
    const r = route(['ModelDisabled', null])
    expect(targetStatus(r.targets[0]!, healthy.get('openai'))).toMatchObject({ label: 'Model disabled', ok: false })
    expect(routeHasUnhealthyTarget(r, healthy)).toBe(true)
    expect(routeHasUnhealthyTarget(route([null]), healthy)).toBe(false)
  })

  it('knows a route whose requests all fail', () => {
    expect(routeHasNoWorkingTarget(route(['ModelDisabled', 'ProviderDrained']))).toBe(true)
    expect(routeHasNoWorkingTarget(route(['ModelDisabled', null]))).toBe(false)
    expect(routeHasNoWorkingTarget(route(['ModelDisabled'], false))).toBe(false)
  })

  it('gives no share to a target the gateway skips, and leaves it out of where requests land', () => {
    const r = route(['ProviderDisabled', null, 'NotListed'])
    r.targets.forEach((t) => (t.priority = 0))
    expect(buildTiers(r)[0]!.targets.map((t) => t.share)).toEqual([0, 50, 50])
    // One the provider no longer lists still gets its requests.
    expect(landingTiers(r)[0]!.targets.map((t) => t.target.modelName)).toEqual(['m1', 'm2'])
    expect(landingTiers(route(['ProviderDisabled', 'ProviderDrained']))).toEqual([])
    expect(landingTiers(route(['ModelDisabled', null]))).toMatchObject([{ position: 1, targets: [{ target: { modelName: 'm1' }, share: 100 }] }])
  })
})
