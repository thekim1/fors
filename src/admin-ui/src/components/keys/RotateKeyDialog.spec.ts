import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import type { VirtualKey } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import RotateKeyDialog from './RotateKeyDialog.vue'

const rotate = vi.fn()
vi.mock('@/api', () => ({ api: { keys: { rotate: (...a: unknown[]) => rotate(...a) } } }))

const key = (over: Partial<VirtualKey> = {}) =>
  ({ id: 'k1', name: 'Chat app', status: 'Active', createdAt: '2026-05-14T12:00:00Z', expiresAt: null, graceUntil: null, integrationRole: 'None', ...over }) as VirtualKey

function mountDialog(data: VirtualKey, role = 'gateway-admin') {
  const pinia = createPinia()
  setActivePinia(pinia)
  const auth = useAuthStore()
  auth.user = { isAuthenticated: true, name: 'n', email: null, roles: [role], departmentCodes: [], sessionExpiresAt: null }
  auth.status = 'authenticated'
  return mount(RotateKeyDialog, {
    props: { open: true, keyData: data },
    global: { plugins: [pinia], stubs: { UiDialog: { template: '<div><slot /><slot name="actions" /></div>' } } },
  })
}

const label = (w: ReturnType<typeof mountDialog>, mode: string) => w.get(`input[value=${mode}]`).element.closest('label')!.textContent

describe('RotateKeyDialog', () => {
  // Tuesday 10 November 2026, 13:00 in Stockholm. Only the date is fixed; timers run as usual.
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'], now: new Date('2026-11-10T12:00:00Z') })
    rotate.mockReset()
    rotate.mockResolvedValue({ key: key({ id: 'k2' }), secret: 'fors-sk-new', previousKey: key() })
  })
  afterEach(() => vi.useRealTimers())

  it('keeps the old key for 24 hours unless told otherwise, and says when each overlap ends', async () => {
    const wrapper = mountDialog(key())
    expect((wrapper.get('input[value=Grace24Hours]').element as HTMLInputElement).checked).toBe(true)
    expect(label(wrapper, 'Grace24Hours')).toContain('Both keys work until 11 Nov 2026, 13:00')
    expect(label(wrapper, 'Grace7Days')).toContain('Both keys work until 17 Nov 2026, 13:00')
    expect(wrapper.find('#rotate-expires').exists()).toBe(false) // the old key has no expiry

    await wrapper.get('input[value=Grace7Days]').setValue()
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(rotate).toHaveBeenCalledWith('k1', { mode: 'Grace7Days' })
  })

  it('suggests a later expiry for a key that expires tomorrow, and sends the date chosen', async () => {
    const wrapper = mountDialog(key({ expiresAt: '2026-11-11T12:00:00Z' })) // valid for 181 days
    expect(label(wrapper, 'Grace7Days')).toContain('Both keys work until the old key expires, 11 Nov 2026, 13:00')
    const field = wrapper.get<HTMLInputElement>('#rotate-expires')
    expect(field.element.value).toBe('2027-05-10')

    await field.setValue('2027-12-31')
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    const [, request] = rotate.mock.calls[0]!
    expect(request.mode).toBe('Grace24Hours')
    expect(request.expiresAt.slice(0, 10)).toBe('2027-12-31')
    expect(request).not.toHaveProperty('neverExpires')
  })

  it('an emptied date means no expiry, and a passed one is refused before anything is sent', async () => {
    const wrapper = mountDialog(key({ expiresAt: '2026-11-11T12:00:00Z' }))
    await wrapper.get('#rotate-expires').setValue('2026-11-09')
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(wrapper.text()).toContain('Choose today or a later date.')
    expect(rotate).not.toHaveBeenCalled()

    await wrapper.get('#rotate-expires').setValue('')
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(rotate).toHaveBeenCalledWith('k1', { mode: 'Grace24Hours', neverExpires: true })
  })

  it('does not ask others than gateway admins for the expiry of an integration’s credential key', async () => {
    const credential = key({ expiresAt: '2026-11-11T12:00:00Z', integrationRole: 'Credential' })
    const wrapper = mountDialog(credential, 'department-admin')
    expect(wrapper.find('#rotate-expires').exists()).toBe(false)
    expect(wrapper.text()).toContain('Only a gateway admin can change that')
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(rotate).toHaveBeenCalledWith('k1', { mode: 'Grace24Hours' })

    expect(mountDialog(credential).find('#rotate-expires').exists()).toBe(true)
  })
})
