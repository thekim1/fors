import type { DataResidency, OpsProviderHealth, Route, RouteTarget } from '@/api/types'
import { CIRCUIT_LABEL, TARGET_PROBLEM_LABEL, type Tone } from '@/utils/labels'

export interface TierTarget {
  target: RouteTarget
  /** Share of this tier's traffic, 0-100: 0 for a target the gateway skips. */
  share: number
}

export interface Tier {
  priority: number
  /** 1-based position in the chain. */
  position: number
  targets: TierTarget[]
}

/** The gateway sends the target nothing. One the provider no longer lists still gets its requests (and fails). */
const isSkipped = (t: RouteTarget): boolean => t.problem === 'ModelDisabled' || t.problem === 'ProviderDisabled' || t.problem === 'ProviderDrained'

function withShares(targets: RouteTarget[]): TierTarget[] {
  const weight = (t: RouteTarget) => (isSkipped(t) ? 0 : t.weight)
  const total = targets.reduce((sum, t) => sum + weight(t), 0)
  return targets.map((target) => ({ target, share: total > 0 ? Math.round((weight(target) / total) * 100) : 0 }))
}

/** Lower priority number is tried first; targets with the same priority split traffic by weight. */
export function buildTiers(route: Route, allowed: readonly DataResidency[] | null = null): Tier[] {
  const byPriority = new Map<number, RouteTarget[]>()
  for (const target of route.targets) {
    if (allowed && !(target.residency && allowed.includes(target.residency))) continue
    byPriority.set(target.priority, [...(byPriority.get(target.priority) ?? []), target])
  }
  return [...byPriority.entries()]
    .sort(([a], [b]) => a - b)
    .map(([priority, targets], index) => ({ priority, position: index + 1, targets: withShares(targets) }))
}

/** The tiers requests land on now: without the targets the gateway skips. */
export const landingTiers = (route: Route, allowed: readonly DataResidency[] | null = null): Tier[] =>
  buildTiers({ ...route, targets: route.targets.filter((t) => !isSkipped(t)) }, allowed)

export interface TargetStatus {
  label: string
  tone: Tone
  ok: boolean
}

/** Why the target does not work, else its provider's state; null when no health data is available for the provider. */
export function targetStatus(target: RouteTarget, health: OpsProviderHealth | undefined): TargetStatus | null {
  if (target.problem) return { label: TARGET_PROBLEM_LABEL[target.problem], tone: 'warn', ok: false }
  if (!health) return null
  if (!health.isEnabled) return { label: 'Disabled', tone: 'neutral', ok: false }
  if (health.isDrained) return { label: 'Drained', tone: 'neutral', ok: false }
  const circuit = CIRCUIT_LABEL[health.circuitState]
  return { label: circuit.label, tone: circuit.tone, ok: health.circuitState === 'Closed' }
}

export function routeHasUnhealthyTarget(route: Route, health: Map<string, OpsProviderHealth>): boolean {
  return route.targets.some((t) => targetStatus(t, health.get(t.providerName ?? ''))?.ok === false)
}

/** An enabled route whose requests all fail: none of its targets works. */
export const routeHasNoWorkingTarget = (route: Route): boolean => route.isEnabled && route.targets.every((t) => !!t.problem)
