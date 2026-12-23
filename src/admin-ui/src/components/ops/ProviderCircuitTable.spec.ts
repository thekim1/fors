import { mount } from '@vue/test-utils'
import { expect, it } from 'vitest'
import type { OpsProviderHealth, ProviderStatus } from '@/api/types'
import ProviderCircuitTable from './ProviderCircuitTable.vue'

const provider = (name: string, status: ProviderStatus) =>
  ({ id: name, name, status, statusReason: '', circuitState: 'Closed', requests24h: 0, p50FirstTokenMs: null, p95FirstTokenMs: null }) as unknown as OpsProviderHealth

it('lists what needs someone first and providers that are switched off last, by name within each', () => {
  const providers = [provider('a', 'Disabled'), provider('b', 'Healthy'), provider('c', 'NoRecentTraffic'), provider('d', 'Degraded'), provider('e', 'Healthy'), provider('f', 'Unhealthy'), provider('g', 'CircuitOpen')]
  const wrapper = mount(ProviderCircuitTable, { props: { providers } })
  expect(wrapper.findAll('tbody tr').map((r) => r.get('span.font-medium').text())).toEqual(['g', 'f', 'd', 'b', 'e', 'c', 'a'])
  expect(providers[0]!.name).toBe('a') // the page's own list is not reordered
})
