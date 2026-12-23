import { describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { pageRouter } from '@/test/helpers'
import BudgetsView from './BudgetsView.vue'

vi.mock('@/api', () => ({ api: { budgets: { list: () => Promise.resolve([]), alerts: () => Promise.resolve([]) } } }))

async function mountView(query: Record<string, string> = {}) {
  setActivePinia(createPinia())
  const wrapper = mount(BudgetsView, { global: { plugins: [await pageRouter('budgets', {}, query)] } })
  await flushPromises()
  return wrapper.get('table').element.parentElement!.textContent!
}

describe('BudgetsView without budgets', () => {
  it('says there are none yet, and blames the filter only when there is one', async () => {
    const empty = await mountView()
    expect(empty).toContain('No budgets yet.')
    expect(empty).not.toContain('Clear filters')
    const filtered = await mountView({ scope: 'Team' })
    expect(filtered).toContain('No budgets match this filter.')
    expect(filtered).toContain('Clear filters')
  })
})
