import { describe, expect, it } from 'vitest'
import type { OpsProviderHealth, Route, TargetProblem } from '@/api/types'
import { routeHasNoWorkingTarget, routeHasUnhealthyTarget, targetStatus } from './tiers'

const route = (problems: (TargetProblem | null)[], isEnabled = true): Route => ({
  id: 'r', name: 'fors/chat', description: null, kind: 'Chat', isEnabled,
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
})
