import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory, createRouter } from 'vue-router'
import { inlineOverlay } from '@/test/fixtures'
import { button } from '@/test/helpers'
import MissingCostsSection from './MissingCostsSection.vue'

const missingCosts = vi.fn()
const fillMissingCosts = vi.fn()
vi.mock('@/api', () => ({
  api: { usage: { missingCosts: (...a: unknown[]) => missingCosts(...a), fillMissingCosts: (...a: unknown[]) => fillMissingCosts(...a) } },
}))

const found = {
  from: '2026-12-01T00:00:00Z',
  to: '2026-12-22T00:00:00Z',
  models: [
    { modelId: 'a', model: 'claude', providerName: 'anthropic', requests: 1200, beforeFirstPrice: 1000, costUsd: 12.5 },
    { modelId: 'b', model: 'local', providerName: 'onprem', requests: 10, beforeFirstPrice: 0, costUsd: 0.5 },
  ],
}

async function mountSection() {
  setActivePinia(createPinia())
  const router = createRouter({ history: createMemoryHistory(), routes: [{ path: '/settings/missing-costs', component: { render: () => null } }] })
  await router.push('/settings/missing-costs')
  const wrapper = mount(MissingCostsSection, { global: { plugins: [router], stubs: { UiDialog: inlineOverlay } } })
  await flushPromises()
  return { wrapper, router }
}

async function mountFound() {
  const { wrapper } = await mountSection()
  await wrapper.get('[data-test=find-missing]').trigger('click')
  await flushPromises()
  return wrapper
}

beforeEach(() => {
  missingCosts.mockReset().mockResolvedValue(found)
  fillMissingCosts.mockReset().mockResolvedValue({ requests: 5, costUsd: 1, more: false })
})

describe('MissingCostsSection', () => {
  it('searches only when asked, and shows each model with its missing cost', async () => {
    await mountSection()
    expect(missingCosts).not.toHaveBeenCalled()

    const wrapper = await mountFound()
    expect(wrapper.text()).toMatch(/1\s?000 before its first price/)
    expect(button(wrapper, 'Fill in').text()).toMatch(/1\s?210 costs/)
  })

  it('fills in the chosen models after a confirmation, calling again until nothing is left', async () => {
    const wrapper = await mountFound()
    await wrapper.findAll('input[type=checkbox]')[1]!.setValue(false)
    await wrapper.get('[data-test=fill-missing]').trigger('click')
    expect(fillMissingCosts).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain('It cannot be undone')

    fillMissingCosts.mockResolvedValueOnce({ requests: 1000, costUsd: 10, more: true })
    missingCosts.mockResolvedValue({ ...found, models: [] })
    await wrapper.findAll('button').filter((b) => b.text() === 'Fill in costs').at(-1)!.trigger('click')
    await flushPromises()
    expect(fillMissingCosts).toHaveBeenCalledTimes(2)
    expect(fillMissingCosts).toHaveBeenLastCalledWith({ from: found.from, to: found.to, modelIds: ['a'] })
    expect(wrapper.text()).toContain('No costs are missing in this period.')
  })

  it('forgets what it found when the period changes', async () => {
    const { wrapper, router } = await mountSection()
    await wrapper.get('[data-test=find-missing]').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-test=fill-missing]').exists()).toBe(true)
    await router.push('/settings/missing-costs?period=90d')
    await flushPromises()
    expect(wrapper.find('[data-test=fill-missing]').exists()).toBe(false)
  })

  it('shows why a search failed', async () => {
    missingCosts.mockRejectedValue(new Error('offline'))
    const wrapper = await mountFound()
    expect(wrapper.find('[role=alert]').exists()).toBe(true)
    expect(wrapper.find('[data-test=fill-missing]').exists()).toBe(false)
  })
})
