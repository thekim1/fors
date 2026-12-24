import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { ApiError } from '@/api/client'
import type { Department, DepartmentEmail as Email } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import { buttonByLabel } from '@/test/helpers'
import DepartmentEmail from './DepartmentEmail.vue'

const email = vi.fn()
const updateEmail = vi.fn()
vi.mock('@/api', () => ({ api: { departments: { email: (...a: unknown[]) => email(...a), updateEmail: (...a: unknown[]) => updateEmail(...a) } } }))

const department = (id: string): Department => ({ id, version: 1, name: `Förvaltning ${id}`, costCenterCode: id, isActive: true, teamCount: 0, createdAt: '2026-01-01T00:00:00Z', memberGroups: [] })
const state = (overrides: Partial<Email> = {}): Email => ({ version: 1, enabled: true, addresses: ['it@umea.se'], serverReady: true, updatedAt: null, lastSentAt: null, lastFailure: null, lastFailureAt: null, ...overrides })

async function mountSection(initial: Email, role = 'department-admin') {
  const pinia = createPinia()
  setActivePinia(pinia)
  useAuthStore().user = { isAuthenticated: true, name: 'Anna', email: null, roles: [role], departmentCodes: ['d1'], sessionExpiresAt: null } as never
  useAuthStore().status = 'authenticated'
  email.mockResolvedValue(initial)
  const wrapper = mount(DepartmentEmail, {
    props: { department: department('d1') }, attachTo: document.body,
    global: { plugins: [pinia], stubs: { UiDrawer: { props: ['open'], template: '<div v-if="open" data-test="drawer"><slot /><slot name="footer" :close="() => {}" /></div>' } } },
  })
  await flushPromises()
  return wrapper
}

beforeEach(() => {
  document.body.innerHTML = ''
  email.mockReset()
  updateEmail.mockReset()
})

describe('DepartmentEmail', () => {
  it('turns it on with the addresses that are typed, and shows what was saved', async () => {
    const wrapper = await mountSection(state({ enabled: false, addresses: [] }))
    expect(wrapper.text()).toContain('Off')
    await buttonByLabel(wrapper, 'Change email notifications').trigger('click')
    await wrapper.get('[role=switch]').trigger('click')

    // On without an address: said here, not sent.
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(updateEmail).not.toHaveBeenCalled()
    expect(document.activeElement?.id).toBe('dept-email-addresses')

    await wrapper.get('#dept-email-addresses').setValue(' it@umea.se; chef@umea.se\n')
    updateEmail.mockResolvedValue(state({ addresses: ['it@umea.se', 'chef@umea.se'] }))
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(updateEmail).toHaveBeenCalledWith('d1', { enabled: true, addresses: ['it@umea.se', 'chef@umea.se'], version: 1 })
    expect(wrapper.find('[data-test=drawer]').exists()).toBe(false)
    expect(wrapper.text()).toContain('On')
    expect(wrapper.text()).toContain('chef@umea.se')
  })

  it('shows a refused address at the field and keeps the drawer open', async () => {
    const wrapper = await mountSection(state())
    await buttonByLabel(wrapper, 'Change email notifications').trigger('click')
    updateEmail.mockRejectedValue(new ApiError(400, 'PUT', { title: 'Invalid', errors: { Addresses: ['“it” is not an email address.'] } } as never))
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(wrapper.get('[data-test=drawer]').text()).toContain('“it” is not an email address.')
  })

  it('says when nothing is sent although it is on, and why the last email was refused', async () => {
    const off = await mountSection(state({ serverReady: false }))
    expect(off.text()).toContain('a gateway admin has to turn on')
    off.unmount()
    const gateway = await mountSection(state({ serverReady: false }), 'gateway-admin')
    expect(gateway.text()).toContain('off under Settings')
    gateway.unmount()
    const refused = await mountSection(state({ lastFailure: 'RecipientsRefused', lastFailureAt: '2026-12-24T08:00:00Z' }))
    expect(refused.text()).toContain('refused one or more recipients')
  })

  it('shows the chosen department’s, also when the answers come in the wrong order', async () => {
    const wrapper = await mountSection(state())
    let slow!: (value: Email) => void
    email.mockReturnValueOnce(new Promise<Email>((resolve) => (slow = resolve))).mockResolvedValueOnce(state({ addresses: ['tre@umea.se'] }))
    await wrapper.setProps({ department: department('d2') })
    await wrapper.setProps({ department: department('d3') })
    await flushPromises()
    slow(state({ addresses: ['tva@umea.se'] }))
    await flushPromises()
    expect(wrapper.text()).toContain('tre@umea.se')
    expect(wrapper.text()).not.toContain('tva@umea.se')
  })
})
