import type { Impact } from '@/api/types'

/** What an admin is about to do to a model or provider. */
export type ImpactChange = 'disable' | 'drain' | 'rename' | 'delete'

/** Nothing uses it: no question is needed. */
export const hasImpact = (i: Impact): boolean => i.routes.length + i.routingRules.length + i.keyCount + i.requests7d > 0

/** Routes and rules that must be changed first: the server refuses otherwise. A rename keeps routes, which hold the model itself. */
export function inTheWay(i: Impact, change: ImpactChange, of: 'model' | 'provider'): boolean {
  const rules = i.routingRules.some((r) => r.direct)
  return change === 'delete' ? rules || i.routes.length > 0 : change === 'rename' && of === 'model' && rules
}
