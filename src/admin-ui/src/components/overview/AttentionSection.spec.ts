import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createMemoryHistory, createRouter } from 'vue-router'
import type { AttentionItem } from '@/api/types'
import AttentionSection from './AttentionSection.vue'

const list = vi.fn()
vi.mock('@/api', () => ({ api: { attention: { list: () => list() } } }))

const items = (count: number) =>
  Array.from({ length: count }, (_, i) => ({ kind: 'RouteFails', severity: 'Critical', id: `r${i}`, name: `route-${i}` }) as unknown as AttentionItem)

async function mountSection() {
  const page = { render: () => null }
  const router = createRouter({ history: createMemoryHistory(), routes: [{ path: '/', component: page }, { path: '/routes/:route?', name: 'routes', component: page }] })
  const wrapper = mount(AttentionSection, { global: { plugins: [router] } })
  await flushPromises()
  return { wrapper, router }
}
const titles = (w: Awaited<ReturnType<typeof mountSection>>['wrapper']) => w.findAll('article h3').map((h) => h.text())

describe('AttentionSection', () => {
  beforeEach(() => list.mockReset())

  it('shows the three first, says how many there are, and shows exactly that many', async () => {
    list.mockResolvedValue(items(5))
    const { wrapper } = await mountSection()
    expect(titles(wrapper)).toEqual(['route-0', 'route-1', 'route-2'])
    const all = wrapper.get('[data-test=attention-all]')
    expect(all.text()).toBe('Show all (5)')
    expect(all.attributes('aria-expanded')).toBe('false')

    await all.trigger('click')
    expect(titles(wrapper)).toHaveLength(5)
    expect(all.attributes('aria-expanded')).toBe('true')
    await all.trigger('click')
    expect(titles(wrapper)).toHaveLength(3)
  })

  it('has no button when everything shows, and is not there when nothing needs attention', async () => {
    list.mockResolvedValue(items(3))
    expect((await mountSection()).wrapper.find('[data-test=attention-all]').exists()).toBe(false)
    list.mockResolvedValue([])
    expect((await mountSection()).wrapper.find('section').exists()).toBe(false)
  })

  it('opens the page where the item is fixed', async () => {
    list.mockResolvedValue(items(1))
    const { wrapper, router } = await mountSection()
    await wrapper.get('article button').trigger('click')
    await flushPromises()
    expect(router.currentRoute.value.fullPath).toBe('/routes/route-0')
  })

  it('says so when the list cannot be loaded, instead of looking as if all is well', async () => {
    list.mockRejectedValueOnce(new Error('down')).mockResolvedValue(items(1))
    const { wrapper } = await mountSection()
    expect(wrapper.text()).toContain('could not be loaded')
    await wrapper.get('button').trigger('click')
    await flushPromises()
    expect(titles(wrapper)).toEqual(['route-0'])
  })
})
