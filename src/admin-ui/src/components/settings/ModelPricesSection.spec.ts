import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import type { ModelPriceSync } from '@/api/types'
import ModelPricesSection from './ModelPricesSection.vue'

const modelPrices = vi.fn()
const runModelPrices = vi.fn()
vi.mock('@/api', () => ({
  api: { settings: { modelPrices: (...a: unknown[]) => modelPrices(...a), runModelPrices: (...a: unknown[]) => runModelPrices(...a) } },
}))

const status = (overrides: Partial<ModelPriceSync> = {}): ModelPriceSync => ({
  enabled: true,
  priceListUrl: 'https://models.dev/api.json',
  lastRunAt: '2026-10-28T08:00:00Z',
  followed: 12,
  updated: 2,
  enriched: 1,
  error: null,
  nextRunAt: '2026-10-29T08:00:00Z',
  running: false,
  gdmCatalogUrl: null,
  gdmCatalogLoadedAt: null,
  gdmCatalogError: null,
  gdmSekPerUsd: null,
  riksbankRateUrl: null,
  riksbankSekPerUsd: null,
  riksbankRateDate: null,
  riksbankRateError: null,
  ranElsewhere: false,
  ...overrides,
})

async function mountCard(initial: ModelPriceSync) {
  setActivePinia(createPinia())
  modelPrices.mockResolvedValue(initial)
  const wrapper = mount(ModelPricesSection)
  await flushPromises()
  return wrapper
}

beforeEach(() => {
  modelPrices.mockReset()
  runModelPrices.mockReset()
})

describe('ModelPricesSection', () => {
  it('says it is loading until the status arrives, not an empty card', async () => {
    setActivePinia(createPinia())
    let answer!: (value: ModelPriceSync) => void
    modelPrices.mockReturnValue(new Promise<ModelPriceSync>((resolve) => (answer = resolve)))
    const wrapper = mount(ModelPricesSection)
    await flushPromises()
    expect(wrapper.find('[role=status]').text()).toContain('Loading')

    answer(status())
    await flushPromises()
    expect(wrapper.find('[role=status]').exists()).toBe(false)
    expect(wrapper.text()).toContain('12 models follow the list')
  })

  it('shows the last check', async () => {
    const wrapper = await mountCard(status())
    expect(wrapper.text()).toContain('12 models follow the list, 2 prices updated')
    expect(wrapper.text()).toContain('1 models given details')
    expect(wrapper.text()).toContain('Next check')
  })

  it('has no figures of a check another instance did', async () => {
    const wrapper = await mountCard(status({ ranElsewhere: true, followed: 0, updated: 0, enriched: 0 }))
    expect(wrapper.text()).toContain('by another instance of the admin API')
    expect(wrapper.text()).not.toContain('0 models')
  })

  it('shows a failed check', async () => {
    const wrapper = await mountCard(status({ error: 'The price list answered 503.' }))
    expect(wrapper.text()).toContain('The price list answered 503.')
    expect(wrapper.text()).toContain('Prices are unchanged')
  })

  it('explains when updates are switched off and offers no check', async () => {
    const wrapper = await mountCard(status({ enabled: false, lastRunAt: null, nextRunAt: null }))
    expect(wrapper.text()).toContain('Admin__AutoUpdatePrices')
    expect(wrapper.text()).not.toContain('Check now')
  })

  it('starts a check', async () => {
    const wrapper = await mountCard(status())
    runModelPrices.mockResolvedValue(status())
    await wrapper.findAll('button').find((b) => b.text().includes('Check now'))!.trigger('click')
    await flushPromises()
    expect(runModelPrices).toHaveBeenCalledOnce()
    expect(wrapper.text()).toContain('Checking now')
    wrapper.unmount()
  })
})
