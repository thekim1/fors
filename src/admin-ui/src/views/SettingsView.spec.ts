import { afterEach, describe, expect, it, vi } from 'vitest'
import { defineComponent, h } from 'vue'
import { flushPromises, mount } from '@vue/test-utils'
import { createMemoryHistory, createRouter, RouterView } from 'vue-router'
import SettingsView from './SettingsView.vue'

// The sections load their own data; here only the page around them is under test. A click makes one unsaved.
const names = ['TrustedProxiesSection', 'RetentionSection', 'PersonalDataSection', 'RequestLogSection', 'ModelPricesSection', 'MissingCostsSection', 'ModelAvailabilitySection', 'EmailSection', 'AlertsSection', 'BrandingSection', 'SignInSection', 'VersionSection']
const stubs = Object.fromEntries(names.map((name) => [
  name,
  defineComponent({ name, emits: ['dirty'], setup: (_, { emit }) => () => h('button', { 'data-section': name, onClick: () => emit('dirty', true) }) }),
]))

async function open(path: string) {
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/settings/:section?', name: 'settings', component: SettingsView, props: true },
      { path: '/other', component: { render: () => null } },
    ],
  })
  await router.push(path)
  const wrapper = mount({ render: () => h(RouterView) }, { attachTo: document.body, global: { plugins: [router], stubs } })
  await flushPromises()
  return { router, wrapper, shown: () => wrapper.findAll('[data-section]').map((s) => s.attributes('data-section')) }
}

afterEach(() => {
  vi.restoreAllMocks()
  document.body.innerHTML = ''
})

describe('SettingsView', () => {
  it('lists the sections grouped by the question, and opens the first without a section or with an unknown one', async () => {
    for (const path of ['/settings', '/settings/no-such-section']) {
      const { wrapper, shown } = await open(path)
      const nav = wrapper.get('[data-test=settings-sections]')
      expect(nav.findAll('h2').map((x) => x.text())).toEqual(['Network', 'Data', 'Models', 'Monitoring', 'This console'])
      expect(nav.findAll('section').map((s) => s.findAll('a').map((a) => a.text()))).toEqual([
        ['Trusted proxies'], ['Data retention', 'Personal data', 'Request logging'], ['Model prices', 'Missing costs', 'Model availability'], ['Email notifications', 'Alerts'], ['Branding', 'Sign-in', 'Version'],
      ])
      expect(nav.findAll('[aria-current=page]').map((a) => a.text())).toEqual(['Trusted proxies'])
      expect(shown()).toEqual(['TrustedProxiesSection'])
      wrapper.unmount()
    }
  })

  it('shows the section the address names, and its own form only', async () => {
    const { wrapper, shown } = await open('/settings')
    const found: (string | undefined)[] = []
    for (const link of wrapper.findAll('[data-test=settings-sections] a')) {
      await link.trigger('click')
      await flushPromises()
      expect(wrapper.get('#settings-section-title').text()).toBe(link.text())
      found.push(...shown())
    }
    expect(found).toEqual(names)
    wrapper.unmount()
  })

  it('asks before another section or page opens while the open one has unsaved changes', async () => {
    const { router, wrapper, shown } = await open('/settings/retention')
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    await wrapper.get('[data-section]').trigger('click')

    const picker = wrapper.get('select#settings-section')
    await picker.setValue('branding')
    await flushPromises()
    expect(confirm).toHaveBeenCalledTimes(1)
    expect(shown()).toEqual(['RetentionSection'])
    expect((picker.element as HTMLSelectElement).value).toBe('retention')

    confirm.mockReturnValue(true)
    await picker.setValue('branding')
    await flushPromises()
    expect(router.currentRoute.value.path).toBe('/settings/branding')
    expect(shown()).toEqual(['BrandingSection'])

    // What was left is gone, so leaving the page does not ask again.
    await router.push('/other')
    expect(confirm).toHaveBeenCalledTimes(2)
    wrapper.unmount()
  })
})
