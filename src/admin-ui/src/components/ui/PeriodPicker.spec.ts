import { flushPromises, mount } from '@vue/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'
import PeriodPicker from './PeriodPicker.vue'

afterEach(() => {
  vi.useRealTimers()
  document.body.innerHTML = ''
})

const open = async (props: { period: string; from?: string; to?: string; presets?: string[] }) => {
  const wrapper = mount(PeriodPicker, { props: { idPrefix: 't', ...props }, attachTo: document.body })
  await wrapper.get('[data-test=period]').trigger('click')
  await flushPromises()
  return wrapper
}
const periods = (wrapper: Awaited<ReturnType<typeof open>>) => wrapper.findAll('li button').map((b) => b.attributes('data-test'))

describe('PeriodPicker', () => {
  it('says the period with its dates, and offers 7 and 30 days, this month and custom dates by default', async () => {
    vi.useFakeTimers({ now: new Date('2026-12-04T12:00:00'), toFake: ['Date'] })
    const wrapper = await open({ period: '7d' })
    expect(wrapper.get('[data-test=period]').text()).toMatch(/Period: Last 7 days\s*28 Nov – 4 Dec/)
    expect(periods(wrapper)).toEqual(['period-7d', 'period-30d', 'period-month'])
    expect(wrapper.get('[data-test=period-month]').text()).toContain('1–4 Dec')
    expect(document.activeElement).toBe(wrapper.get('[data-test=period-7d]').element)
    await wrapper.get('[data-test=period-30d]').trigger('click')
    await flushPromises()
    expect(wrapper.emitted('change')).toEqual([[{ period: '30d', from: '', to: '' }]])
    expect(document.activeElement).toBe(wrapper.get('[data-test=period]').element)
  })

  it('uses custom dates only when both are chosen and the button is pressed', async () => {
    const wrapper = await open({ period: 'custom', from: '2026-11-01', to: '2026-11-05' })
    expect(wrapper.get('[data-test=period]').text()).toContain('1–5 Nov')
    await wrapper.get('#t-from').setValue('')
    await wrapper.get('[data-test=use-dates]').trigger('click')
    expect(wrapper.emitted('change')).toBeUndefined()
    await wrapper.get('#t-from').setValue('2026-11-03')
    expect(wrapper.emitted('change')).toBeUndefined()
    await wrapper.get('[data-test=use-dates]').trigger('click')
    expect(wrapper.emitted('change')).toEqual([[{ period: 'custom', from: '2026-11-03', to: '2026-11-05' }]])
  })

  it("has a page's own periods, without dates to choose when custom is not one, and closes with Esc and a press elsewhere", async () => {
    const wrapper = await open({ period: '24h', presets: ['24h', '7d'] })
    expect(periods(wrapper)).toEqual(['period-24h', 'period-7d'])
    expect(wrapper.find('input[type=date]').exists()).toBe(false)
    await wrapper.get('[role=dialog]').trigger('keydown', { key: 'Escape' })
    expect(wrapper.find('[role=dialog]').exists()).toBe(false)
    await wrapper.get('[data-test=period]').trigger('click')
    document.body.dispatchEvent(new Event('pointerdown', { bubbles: true }))
    await flushPromises()
    expect(wrapper.find('[role=dialog]').exists()).toBe(false)
  })
})
