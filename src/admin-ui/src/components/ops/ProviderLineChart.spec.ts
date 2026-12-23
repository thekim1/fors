import { mount } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'
import ProviderLineChart from './ProviderLineChart.vue'

const props = {
  label: 'Provider error rate', slots: [1, 2, 3, 4], format: String, formatSlot: String,
  series: [
    { id: 'a', name: 'eu', color: 'red', values: [0, 0, 0, 0] },
    { id: 'b', name: 'claude', color: 'blue', values: [0, 0, null, 0] },
  ],
}

describe('ProviderLineChart', () => {
  it('draws a dot for a period with traffic that has none beside it', () => {
    const wrapper = mount(ProviderLineChart, { props })
    expect(wrapper.find('[data-series=a] [data-test=dots]').exists()).toBe(false)
    expect(wrapper.get('[data-series=b] [data-test=dots]').attributes()).toMatchObject({ d: 'M 600.0 200.0 l 0.01 0', 'stroke-width': '8' })
  })

  it('brings the provider chosen in the legend to the front, and lets it go again', async () => {
    const wrapper = mount(ProviderLineChart, { props })
    const drawn = () => wrapper.findAll('[data-series]').map((g) => `${g.attributes('data-series')} ${g.attributes('opacity')}`)
    expect(drawn()).toEqual(['a 1', 'b 1'])
    const first = wrapper.findAll('ul button')[0]!
    await first.trigger('click')
    expect(drawn()).toEqual(['b 0.2', 'a 1'])
    expect(first.attributes('aria-pressed')).toBe('true')
    await wrapper.findAll('ul button')[1]!.trigger('mouseenter')
    expect(drawn()).toEqual(['a 0.2', 'b 1'])
    await wrapper.findAll('ul button')[1]!.trigger('mouseleave')
    await first.trigger('click')
    expect(drawn()).toEqual(['a 1', 'b 1'])
  })
})
