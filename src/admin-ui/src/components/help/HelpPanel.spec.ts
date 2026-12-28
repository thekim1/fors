import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, type VueWrapper } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory, createRouter } from 'vue-router'
import { api } from '@/api'
import type { HandbookFile } from '@/api/types'
import AppShell from '@/components/layout/AppShell.vue'
import UiDrawer from '@/components/ui/UiDrawer.vue'
import { routes } from '@/router'
import { button, buttonByLabel, signIn } from '@/test/helpers'
import FormHelp from './FormHelp.vue'

const file = (path: string, title: string): HandbookFile => ({ path, source: `handbook/${path}`, title, also: [], sha256: '' })
const TEXT: Record<string, string> = {
  'pages/keys.md': '# Keys\n\nSee [roles](../reference/roles.md#viewer) and [Usage](/usage).\n\n## What it is for\n\nAccess.\n\n### PII policy\n\nWhat happens.\n\n### Limits\n\nNumbers.\n',
  'pages/catalog.md': '# Catalogue\n\nModels.\n',
  'reference/roles.md': '# Roles\n\n## Viewer\n\nReads.\n',
}

function screen(width: number): void {
  vi.stubGlobal('matchMedia', (query: string) => ({ matches: width >= 16 * Number(/min-width: (\d+)rem/.exec(query)?.[1] ?? Infinity), addEventListener: () => undefined, removeEventListener: () => undefined }))
}
const focused = () => document.activeElement?.textContent?.trim()

beforeEach(() => {
  vi.restoreAllMocks()
  document.body.innerHTML = ''
  setActivePinia(createPinia())
  signIn('team-admin')
  HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) { this.open = true }
  HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) { this.open = false }
  Element.prototype.scrollIntoView = vi.fn()
  vi.spyOn(api.handbook, 'index').mockResolvedValue({ version: '0.18.0', files: [file('pages/keys.md', 'Keys'), file('pages/catalog.md', 'Catalogue'), file('reference/roles.md', 'Roles')] })
  vi.spyOn(api.handbook, 'page').mockImplementation((path) => Promise.resolve(TEXT[path]!))
})

describe('the Help panel', () => {
  async function open(width: number, address = '/keys') {
    screen(width)
    const router = createRouter({ history: createMemoryHistory(), routes: routes.map((r) => ('component' in r ? { ...r, component: { template: '<div />' } } : r)) as typeof routes })
    await router.push(address)
    const wrapper = mount(AppShell, { global: { plugins: [router] }, attachTo: document.body })
    await wrapper.get('[data-test=page-help]').trigger('click')
    await flushPromises()
    return { wrapper, router, title: () => wrapper.get('[data-test=help-reader] h3').text() }
  }
  const link = (wrapper: VueWrapper, name: string) => wrapper.findAll('[data-test=help-reader] a').find((a) => a.text() === name)!

  it('opens beside the page, about that page, and gives the focus back when it closes', async () => {
    const { wrapper, router, title } = await open(1400)
    expect(wrapper.get('aside#help-panel').attributes('aria-labelledby')).toBe('help-panel-title')
    expect(title()).toBe('Keys')
    expect(focused()).toBe('Keys')
    expect(router.currentRoute.value.path).toBe('/keys')
    expect(wrapper.get('[data-test=page-help]').attributes()).toMatchObject({ 'aria-expanded': 'true', 'aria-controls': 'help-panel' })
    await wrapper.get('#help-panel').trigger('keydown', { key: 'Escape' })
    expect(wrapper.find('#help-panel').exists()).toBe(false)
    expect(document.activeElement?.id).toBe('help-button')
  })

  it('keeps its own links in the panel, with a way back, and leaves a click for a new tab to the browser', async () => {
    const { wrapper, router, title } = await open(1400)
    await link(wrapper, 'roles').trigger('click', { ctrlKey: true })
    expect(title()).toBe('Keys')
    await link(wrapper, 'roles').trigger('click')
    await flushPromises()
    expect(title()).toBe('Roles')
    expect(focused()).toBe('Viewer')
    expect(router.currentRoute.value.path).toBe('/keys')
    expect(wrapper.findAll('#help-panel a').find((a) => a.text() === 'Open as page')!.attributes('href')).toBe('/help/reference/roles#viewer')
    await button(wrapper, 'Back').trigger('click')
    await flushPromises()
    expect(title()).toBe('Keys')
    expect(wrapper.find('#help-panel').text()).not.toContain('Back')
  })

  it('follows to the page that opens without taking the focus, and closes on Help itself', async () => {
    const { wrapper, router, title } = await open(1400)
    const close = buttonByLabel(wrapper, 'Close help').element as HTMLElement
    close.focus()
    await router.push('/catalog')
    await flushPromises()
    expect(title()).toBe('Catalogue')
    expect(focused()).not.toBe('Catalogue')
    await router.push('/help')
    await flushPromises()
    expect(wrapper.find('#help-panel').exists()).toBe(false)
    expect(wrapper.find('[data-test=page-help]').exists()).toBe(false)
  })

  it('is a drawer where there is no room beside the page, and closes when another page opens', async () => {
    const { wrapper, router, title } = await open(1000)
    expect(wrapper.find('aside#help-panel').exists()).toBe(false)
    expect(wrapper.get('dialog').isVisible()).toBe(true)
    expect(title()).toBe('Keys')
    await router.push('/catalog')
    await flushPromises()
    expect(wrapper.find('dialog').exists()).toBe(false)
  })
})

describe("a drawer's Help", () => {
  const Form = {
    components: { UiDrawer, FormHelp },
    data: () => ({ open: true, name: '' }),
    template: `<UiDrawer v-model:open="open" title="New key" :unsaved="name ? 1 : 0">
      <label for="n">Name</label><input id="n" v-model="name" />
      <fieldset><legend>Limits</legend><label for="r">Requests per minute</label><input id="r" /></fieldset>
      <label for="p">PII policy (optional)</label><input id="p" />
      <template #help="{ labels }"><FormHelp path="pages/keys.md" anchor="what-it-is-for" :labels="labels" /></template>
      <template #footer>Save</template>
    </UiDrawer>`,
  }
  async function open(field?: string) {
    const router = createRouter({ history: createMemoryHistory(), routes })
    const wrapper = mount(Form, { global: { plugins: [router] }, attachTo: document.body })
    await wrapper.get('#n').setValue('Mine')
    if (field) wrapper.get<HTMLInputElement>(field).element.focus()
    await wrapper.get('[data-test=drawer-help]').trigger('click')
    await flushPromises()
    return wrapper
  }

  it('opens at the field someone was in, at its group, or at the start of the task', async () => {
    for (const [field, heading] of [['#p', 'PII policy'], ['#r', 'Limits'], ['#n', 'What it is for'], [undefined, 'What it is for']] as const) {
      const wrapper = await open(field)
      expect(focused(), field).toBe(heading)
      wrapper.unmount()
    }
  })

  it('keeps the form as it was: closing Help goes back to the field', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    const wrapper = await open('#p')
    expect(wrapper.get('#n').element.closest('[inert]')).not.toBeNull()
    expect(wrapper.get('footer').text()).toBe('Close help')
    await wrapper.get('dialog').trigger('cancel')
    await flushPromises()
    expect(confirm).not.toHaveBeenCalled()
    expect(wrapper.find('[data-test=help-reader]').exists()).toBe(false)
    expect(wrapper.get<HTMLInputElement>('#n').element.value).toBe('Mine')
    expect(document.activeElement?.id).toBe('p')
    expect(wrapper.get('footer').text()).toBe('Save')
  })

  it('has no link that leads away from the form', async () => {
    const wrapper = await open()
    expect(wrapper.findAll('[data-test=markdown] a').map((a) => a.text())).toEqual(['roles'])
    expect(wrapper.get('[data-test=markdown]').text()).toContain('and Usage.')
  })
})
