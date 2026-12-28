import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory, createRouter } from 'vue-router'
import { api } from '@/api'
import type { HandbookFile, HandbookSearchHit, Role } from '@/api/types'
import { routes } from '@/router'
import { button, signIn } from '@/test/helpers'
import HelpView from './HelpView.vue'

const file = (path: string, source: string, title: string | null): HandbookFile => ({ path, source, title, also: [], sha256: '' })
const files = [file('pages/keys.md', 'handbook/pages/keys.md', 'Keys'), file('operations/runbook.md', 'docs/runbook.md', 'Operational runbook'), file('operations/images/map.png', 'docs/images/map.png', null)]
const TEXT: Record<string, string> = {
  'pages/keys.md': '---\ntitle: Keys\n---\n\n# Keys\n\nThe *Keys* page.\n\n## What it is for\n\nSee [the runbook](../../docs/runbook.md#alerting), [Usage](/usage?tab=requests), [Settings](/settings/retention) and [nothing](../gone.md).\n\n<script>alert(1)</script>\n\n## Related\n\n- [Fors](https://example.org)\n',
  'operations/runbook.md': '# Operational runbook\n\n![The map](images/map.png)\n',
}

async function open(address: string, role: Role = 'gateway-admin') {
  signIn(role)
  const blank = { template: '<div />' }
  const router = createRouter({ history: createMemoryHistory(), routes: routes.map((r) => ('component' in r ? { ...r, component: r.name === 'help' ? HelpView : blank } : r)) as typeof routes })
  await router.push(address)
  const wrapper = mount({ template: '<router-view />' }, { global: { plugins: [router] }, attachTo: document.body })
  await flushPromises()
  return { wrapper, router }
}
const links = (wrapper: ReturnType<typeof mount>, within: string) => Object.fromEntries(wrapper.findAll(`${within} a`).map((a) => [a.text(), a.attributes('href')]))

beforeEach(() => {
  vi.restoreAllMocks()
  document.body.innerHTML = ''
  setActivePinia(createPinia())
  vi.spyOn(api.handbook, 'index').mockResolvedValue({ version: '0.18.0', files })
  vi.spyOn(api.handbook, 'page').mockImplementation((path) => Promise.resolve(TEXT[path]!))
})

describe('HelpView', () => {
  it('lists the pages by group, with the version they belong to', async () => {
    const { wrapper } = await open('/help')
    expect(wrapper.get('h1').text()).toBe('Help')
    expect(wrapper.findAll('[data-test=help-contents] h2').map((h) => h.text())).toEqual(['Pages of the console', 'Install, run and connect'])
    expect(links(wrapper, '[data-test=help-contents]')).toEqual({ Keys: '/help/pages/keys', 'Operational runbook': '/help/operations/runbook' })
    expect(wrapper.get('footer').text()).toBe('Help for Fors 0.18.0')
  })

  it('shows a page: one title, its sections, its links, and HTML as text', async () => {
    const { wrapper } = await open('/help/pages/keys')
    expect(wrapper.findAll('h1').map((h) => h.text())).toEqual(['Keys'])
    expect(links(wrapper, '[data-test=help-sections]')).toEqual({ 'What it is for': '/help/pages/keys#what-it-is-for', Related: '/help/pages/keys#related' })
    expect(wrapper.get('#what-it-is-for').element.tagName).toBe('H2')
    expect(links(wrapper, 'article')).toEqual({ 'the runbook': '/help/operations/runbook#alerting', Usage: '/usage?tab=requests', Settings: '/settings/retention', 'Fors (opens in a new tab)': 'https://example.org' })
    expect(wrapper.get('article').text()).toContain('<script>alert(1)</script>')
    expect(document.title).toBe('Keys · Help · Fors')
  })

  it('links only to pages of the console that the user may open', async () => {
    const { wrapper } = await open('/help/pages/keys', 'team-admin')
    expect(Object.keys(links(wrapper, 'article'))).toEqual(['the runbook', 'Fors (opens in a new tab)'])
    expect(wrapper.get('article').text()).toContain('Usage, Settings and nothing')
  })

  it('moves to another page, its title and the focus with it', async () => {
    const { wrapper, router } = await open('/help/pages/keys')
    await router.push('/help/operations/runbook')
    await flushPromises()
    await vi.waitFor(() => expect(document.activeElement?.id).toBe('page-title'))
    expect(wrapper.get('h1').text()).toBe('Operational runbook')
    expect(wrapper.get('article img').attributes()).toMatchObject({ src: '/api/handbook/files/operations/images/map.png', alt: 'The map' })
  })

  it('says when there is no such page, or no handbook, and shows what there is', async () => {
    const { wrapper } = await open('/help/pages/nothing')
    expect(wrapper.get('[data-test=help-unknown]').text()).toContain('There is no help page here yet')
    expect(wrapper.find('[data-test=help-contents]').exists()).toBe(true)
    wrapper.unmount()
    vi.spyOn(api.handbook, 'index').mockResolvedValue({ version: '0.18.0', files: [] })
    expect((await open('/help')).wrapper.text()).toContain('This installation has no help pages.')
  })

  it('searches on Enter, says how many it found and links to the sections', async () => {
    const hits: HandbookSearchHit[] = [
      { path: 'pages/keys.md', title: 'Keys', section: 'Replace a key', anchor: 'replace-a-key', excerpt: 'To replace a key …' },
      { path: 'pages/keys.md', title: 'Keys', section: 'Keys', anchor: null, excerpt: 'The Keys page' },
    ]
    const search = vi.spyOn(api.handbook, 'search').mockResolvedValueOnce(hits).mockResolvedValue([])
    const { wrapper, router } = await open('/help')
    await wrapper.get('input[type=search]').setValue('  rotera nyckel ')
    expect(search).not.toHaveBeenCalled()
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(search).toHaveBeenCalledExactlyOnceWith('rotera nyckel')
    expect(links(wrapper, '[data-test=help-results]')).toEqual({ 'Keys: Replace a key': '/help/pages/keys#replace-a-key', Keys: '/help/pages/keys' })
    expect(wrapper.get('[role=status]').text()).toBe('2 sections found')
    expect(router.currentRoute.value.fullPath).toBe('/help')
    await button(wrapper, 'Search').trigger('submit')
    await flushPromises()
    expect(wrapper.text()).toContain('Nothing in Help matches.')
    await router.push('/help/pages/keys')
    await flushPromises()
    expect(wrapper.find('[data-test=help-results]').exists()).toBe(false)
  })
})
