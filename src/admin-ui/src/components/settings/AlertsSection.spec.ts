import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { ApiError } from '@/api/client'
import type { AlertSettings } from '@/api/types'
import AlertsSection from './AlertsSection.vue'

const alerts = vi.fn()
const sendTestAlert = vi.fn()
vi.mock('@/api', () => ({ api: { settings: { alerts: () => alerts(), sendTestAlert: () => sendTestAlert() } } }))

async function mountSection(settings: AlertSettings) {
  setActivePinia(createPinia())
  alerts.mockResolvedValue(settings)
  const wrapper = mount(AlertsSection, { global: { stubs: { RouterLink: { template: '<a><slot /></a>' } } } })
  await flushPromises()
  return wrapper
}
const TEST = '[data-test=send-test-alert]'

beforeEach(() => {
  alerts.mockReset()
  sendTestAlert.mockReset()
})

describe('AlertsSection', () => {
  it('offers a test only with a webhook, and asks again when the gateway did not answer', async () => {
    const off = await mountSection({ configured: false, format: 'Json' })
    expect(off.text()).toContain('Off')
    expect(off.text()).toContain('FORS_ALERT_WEBHOOK_URL')
    expect(off.find(TEST).exists()).toBe(false)

    const unknown = await mountSection({ configured: null, format: null })
    expect(unknown.text()).toContain('the gateway did not answer')
    expect(unknown.find(TEST).exists()).toBe(false)
    alerts.mockResolvedValue({ configured: true, format: 'Teams' })
    await unknown.get('button').trigger('click')
    await flushPromises()
    expect(unknown.text()).toContain('On, to Teams')
    expect(unknown.find(TEST).exists()).toBe(true)
  })

  it.each([
    [{ delivered: true, statusCode: 202 }, 'accepted the test alert'],
    [{ delivered: false, statusCode: 404 }, 'HTTP 404'],
    [{ delivered: false, statusCode: null }, 'did not answer within 5 seconds'],
  ])('tells the outcome %o', async (outcome, text) => {
    const wrapper = await mountSection({ configured: true, format: 'Slack' })
    sendTestAlert.mockResolvedValue(outcome)
    await wrapper.get(TEST).trigger('click')
    await flushPromises()
    expect(wrapper.text()).toContain(text)
  })

  it('shows why the test could not be sent', async () => {
    const wrapper = await mountSection({ configured: true, format: 'Slack' })
    sendTestAlert.mockRejectedValue(new ApiError(502, 'POST', { title: 'The gateway could not be reached, or it runs an earlier version.', status: 502 }))
    await wrapper.get(TEST).trigger('click')
    await flushPromises()
    expect(wrapper.find('[role=alert]').exists()).toBe(true)
  })
})
