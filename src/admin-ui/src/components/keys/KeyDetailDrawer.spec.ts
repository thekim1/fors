import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import type { VirtualKey } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import { chooseMenuItem, openMenu } from '@/test/helpers'
import KeyDetailDrawer from './KeyDetailDrawer.vue'

const reveal = vi.fn()
vi.mock('@/api', () => ({ api: { keys: { reveal: (...a: unknown[]) => reveal(...a) }, budgets: { list: vi.fn().mockResolvedValue([]) } } }))

const SECRET = 'fors-sk-AbC1' + 'x'.repeat(32)

function key(overrides: Partial<VirtualKey> = {}): VirtualKey {
  return {
    id: 'k1', teamId: 't', teamName: 'Team', departmentId: 'd', departmentName: 'Dept', name: 'App', description: null, prefix: 'fors-sk-AbC1',
    status: 'Active', isEnabled: true, createdAt: '2026-10-01T00:00:00Z', createdBy: 'me', expiresAt: null, revokedAt: null, graceUntil: null,
    lastUsedAt: null, allowedModels: [], allowedResidencies: [], allowedProviders: ['ollama-cloud'], piiPolicy: 'Off', attachmentPolicy: 'Allowed',
    requestsPerMinute: null, tokensPerMinute: null, rotatedToKeyId: null, canReveal: true, ...overrides,
  } as VirtualKey
}

function mountDrawer(role: string, data: VirtualKey) {
  const pinia = createPinia()
  setActivePinia(pinia)
  const auth = useAuthStore()
  auth.user = { isAuthenticated: true, name: 'n', email: null, roles: [role], departmentCodes: [], sessionExpiresAt: null }
  auth.status = 'authenticated'
  return mount(KeyDetailDrawer, {
    props: { open: true, keyData: data },
    global: {
      plugins: [pinia],
      stubs: { UiDrawer: { template: '<div><slot name="badge" /><slot /><slot name="footer" /></div>' } },
    },
  })
}

describe('KeyDetailDrawer details', () => {
  it('sends the reader to the credential key for an assigned key, also when an old version saved addresses on it', () => {
    const own = mountDrawer('gateway-admin', key({ allowedIpRanges: ['203.0.113.0/24'] }))
    expect(own.text()).toContain('203.0.113.0/24')
    const assigned = mountDrawer('gateway-admin', key({ integrationId: 'i1', integrationRole: 'Assigned', allowedIpRanges: ['203.0.113.0/24'] }))
    expect(assigned.text()).toContain('Set on the integration’s credential key')
    expect(assigned.text()).not.toContain('203.0.113.0/24')
  })

  it('says who created the key by name, and by id only when no name was recorded', async () => {
    const wrapper = mountDrawer('gateway-admin', key({ createdBy: '7f3c', createdByName: 'Astrid Berg' }))
    expect(wrapper.text()).toContain('Created byAstrid Berg')
    expect(wrapper.text()).not.toContain('7f3c')
    await wrapper.setProps({ keyData: key({ createdBy: '7f3c', createdByName: null }) })
    expect(wrapper.text()).toContain('Created by7f3c')
  })
})

describe('KeyDetailDrawer secret', () => {
  beforeEach(() => {
    reveal.mockReset()
    reveal.mockResolvedValue({ secret: SECRET })
    Object.assign(navigator, { clipboard: { writeText: vi.fn().mockResolvedValue(undefined) } })
  })

  it('shows the key masked by default and never reveals it without a click', async () => {
    const wrapper = mountDrawer('gateway-admin', key())
    await flushPromises()
    const text = wrapper.find('[data-testid="key-secret"]').text()
    expect(text.startsWith('fors-sk-AbC1')).toBe(true)
    expect(text).toContain('••••')
    expect(text).not.toContain('xxxx')
    expect(reveal).not.toHaveBeenCalled()
  })

  it('reveals through the audited endpoint, hides again and forgets when the drawer closes', async () => {
    const wrapper = mountDrawer('gateway-admin', key())
    await flushPromises()
    await wrapper.findAll('button').find((b) => b.text().endsWith('Show'))!.trigger('click')
    await flushPromises()
    expect(reveal).toHaveBeenCalledWith('k1', 'Reveal')
    expect(wrapper.find('[data-testid="key-secret"]').text()).toBe(SECRET)
    await wrapper.findAll('button').find((b) => b.text().endsWith('Hide'))!.trigger('click')
    expect(wrapper.find('[data-testid="key-secret"]').text()).not.toContain('xxxx')
    await wrapper.findAll('button').find((b) => b.text().endsWith('Show'))!.trigger('click')
    await flushPromises()
    await wrapper.setProps({ open: false })
    expect(wrapper.find('[data-testid="key-secret"]').text()).not.toContain('xxxx')
  })

  it('copy asks the server (audited as Copy) and writes the secret to the clipboard', async () => {
    const wrapper = mountDrawer('gateway-admin', key())
    await flushPromises()
    await wrapper.findAll('button').find((b) => b.text().endsWith('Copy'))!.trigger('click')
    await flushPromises()
    expect(reveal).toHaveBeenCalledWith('k1', 'Copy')
    expect(navigator.clipboard.writeText).toHaveBeenCalledWith(SECRET)
    expect(wrapper.find('[data-testid="key-secret"]').text()).not.toContain('xxxx')
  })

  it.each(['department-admin', 'viewer'])('does not offer the secret to %s', async (role) => {
    const wrapper = mountDrawer(role, key())
    await flushPromises()
    expect(wrapper.find('[data-testid="key-secret"]').exists()).toBe(false)
    expect(reveal).not.toHaveBeenCalled()
  })

  it('explains that older keys cannot be shown', async () => {
    const wrapper = mountDrawer('gateway-admin', key({ canReveal: false }))
    await flushPromises()
    expect(wrapper.find('[data-testid="key-secret"]').exists()).toBe(false)
    expect(wrapper.text()).toContain('Rotate it')
  })

  it('shows the key’s provider restriction', async () => {
    const wrapper = mountDrawer('gateway-admin', key())
    await flushPromises()
    expect(wrapper.text()).toContain('ollama-cloud')
  })
})

describe('KeyDetailDrawer duplicate', () => {
  it('offers Duplicate also for a revoked key', async () => {
    const wrapper = mountDrawer('department-admin', key({ status: 'Revoked' }))
    await flushPromises()
    await chooseMenuItem(wrapper, 'More actions', 'Duplicate')
    expect(wrapper.emitted('duplicate')).toHaveLength(1)
    expect(wrapper.emitted('revoke')).toBeUndefined()
    wrapper.unmount()
  })

  it('leaves an integration’s credential key to gateway admins', async () => {
    const offered = async (role: string) => {
      const wrapper = mountDrawer(role, key({ integrationId: 'i1', integrationName: 'RAG', integrationRole: 'Credential' }))
      await flushPromises()
      await wrapper.get('button[aria-haspopup=menu]').trigger('click')
      const text = openMenu().text()
      wrapper.unmount()
      return text.includes('Duplicate')
    }
    expect(await offered('department-admin')).toBe(false)
    expect(await offered('gateway-admin')).toBe(true)
  })

  it('lets only gateway admins rotate an integration’s credential key, and says so', async () => {
    const drawer = async (role: string) => {
      const wrapper = mountDrawer(role, key({ integrationId: 'i1', integrationName: 'RAG', integrationRole: 'Credential' }))
      await flushPromises()
      return wrapper
    }
    const rotateButton = (wrapper: ReturnType<typeof mountDrawer>) => wrapper.findAll('button').find((b) => b.text().includes('Rotate'))!
    const manager = await drawer('department-admin')
    expect(manager.text()).toContain('Only gateway admins can rotate or change')
    await rotateButton(manager).trigger('click')
    expect(manager.emitted('rotate')).toBeUndefined()
    const admin = await drawer('gateway-admin')
    expect(admin.text()).not.toContain('Only gateway admins can rotate')
    await rotateButton(admin).trigger('click')
    expect(admin.emitted('rotate')).toHaveLength(1)
  })
})

describe('KeyDetailDrawer residency header', () => {
  it('says what the setting of this key means', () => {
    expect(mountDrawer('gateway-admin', key({ requireMaxResidency: false })).text().replace(/\s+/g, ' ')).toMatch(/Optional ?A request may send/)
    expect(mountDrawer('gateway-admin', key({ requireMaxResidency: true })).text().replace(/\s+/g, ' ')).toMatch(/Required ?Every request must send/)
  })
})
