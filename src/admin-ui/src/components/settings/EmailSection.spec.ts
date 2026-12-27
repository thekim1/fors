import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { ApiError } from '@/api/client'
import type { EmailSettings } from '@/api/types'
import { inlineOverlay } from '@/test/fixtures'
import { button, buttonByLabel } from '@/test/helpers'
import EmailSection from './EmailSection.vue'

const email = vi.fn()
const updateEmail = vi.fn()
const sendTestEmail = vi.fn()
vi.mock('@/api', () => ({
  api: {
    settings: {
      email: (...a: unknown[]) => email(...a),
      updateEmail: (...a: unknown[]) => updateEmail(...a),
      sendTestEmail: (...a: unknown[]) => sendTestEmail(...a),
    },
  },
}))

const LIST = { id: 'list-1', name: 'Drift', addresses: ['drift@umea.se', 'jour@umea.se'], topics: ['Providers' as const] }
const SERVER = { host: 'smtp.umea.se', port: 587, security: 'StartTls' as const, userName: 'fors', fromAddress: 'fors@umea.se', consoleUrl: 'https://fors.umea.se' }
const settings = (overrides: Partial<EmailSettings> = {}): EmailSettings => ({
  version: 1, enabled: true, ...SERVER, passwordSet: true, recipients: [LIST], updatedAt: '2026-12-24T08:00:00Z', lastSentAt: null, lastFailure: null, lastFailureAt: null, ...overrides,
})

async function mountSection(initial = settings()) {
  setActivePinia(createPinia())
  email.mockResolvedValue(initial)
  const wrapper = mount(EmailSection, { attachTo: document.body, global: { stubs: { UiDialog: inlineOverlay } } })
  await flushPromises()
  return wrapper
}

beforeEach(() => {
  document.body.innerHTML = ''
  for (const mock of [email, updateEmail, sendTestEmail]) mock.mockReset()
})

describe('EmailSection', () => {
  it('adds a list and saves it with the stored password untouched', async () => {
    const wrapper = await mountSection()
    await button(wrapper, 'Add list').trigger('click')
    const added = wrapper.findAll('[data-test=email-list]')[1]!
    expect(document.activeElement).toBe(added.get('input').element)
    await added.get('input').setValue(' Ekonomi ')
    await added.get('textarea').setValue('ekonomi@umea.se; anna@umea.se\n\n')
    const boxes = added.findAll('input[type=checkbox]')
    for (const [i, on] of [false, true, false, false, true, false].entries()) await boxes[i]!.setValue(on)
    expect(wrapper.emitted('dirty')).toEqual([[true]])

    updateEmail.mockResolvedValue(settings())
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(updateEmail).toHaveBeenCalledWith({
      version: 1,
      enabled: true, ...SERVER, password: null,
      recipients: [LIST, { id: null, name: 'Ekonomi', addresses: ['ekonomi@umea.se', 'anna@umea.se'], topics: ['Budgets', 'Keys'] }],
    })
    expect(wrapper.find('[data-test=save-bar]').exists()).toBe(false)
  })

  it('fills in this console’s address the first time only, without calling it a change', async () => {
    const first = await mountSection(settings({ updatedAt: null, consoleUrl: null }))
    expect((first.get('#email-console-url').element as HTMLInputElement).value).toBe(window.location.origin)
    expect(first.find('[data-test=save-bar]').exists()).toBe(false)
    first.unmount()
    const later = await mountSection(settings({ consoleUrl: null }))
    expect((later.get('#email-console-url').element as HTMLInputElement).value).toBe('')
  })

  it('follows the encryption with the usual port, but not a port of your own', async () => {
    const wrapper = await mountSection()
    const port = () => (wrapper.get('#email-port').element as HTMLInputElement).value
    await wrapper.get('#email-security').setValue('Tls')
    expect(port()).toBe('465')
    await wrapper.get('#email-port').setValue('2525')
    await wrapper.get('#email-security').setValue('None')
    expect(port()).toBe('2525')
  })

  it.each([
    ['password', 'Enter the password again', 'email-password'],
    ['Recipients[0].Topics', 'Choose at least one', null],
    ['Recipients', 'Add at least one list', 'email-list-add'],
  ])('shows a refused %s where it is and moves there', async (field, message, id) => {
    const wrapper = await mountSection()
    await wrapper.get('#email-from').setValue('gateway@umea.se')
    updateEmail.mockRejectedValue(new ApiError(400, 'PUT', { title: 'Invalid', errors: { [field]: [message] } } as never))
    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    await flushPromises()
    expect(wrapper.text()).toContain(message)
    if (id) expect(document.activeElement?.id).toBe(id)
    else expect(document.activeElement?.tagName).toBe('FIELDSET')
  })

  it('sends a test with what is typed and explains a refusal until something changes', async () => {
    const wrapper = await mountSection()
    await wrapper.get('#email-password').setValue('nytt')
    await wrapper.get('#email-test-to').setValue(' anna@umea.se ')
    sendTestEmail.mockResolvedValue({ sent: false, failure: 'SignInRefused', statusCode: 535 })
    await button(wrapper, 'Send test email').trigger('submit')
    await flushPromises()
    expect(sendTestEmail).toHaveBeenCalledWith({ to: 'anna@umea.se', ...SERVER, password: 'nytt' })
    expect(wrapper.text()).toContain('refused the user name or password, or does not allow signing in this way. (SMTP 535)')
    await wrapper.get('#email-user').setValue('annan')
    expect(wrapper.text()).not.toContain('SMTP 535')

    sendTestEmail.mockResolvedValue({ sent: true, failure: null, statusCode: null })
    await button(wrapper, 'Send test email').trigger('submit')
    await flushPromises()
    expect(wrapper.text()).toContain('The mail server took the test email')
  })

  it('asks for a port number before it saves or sends a test', async () => {
    const wrapper = await mountSection()
    for (const wrong of ['smtp', '0', '70000']) {
      await wrapper.get('#email-port').setValue(wrong)
      await wrapper.get('[data-test=save-bar-save]').trigger('click')
      await flushPromises()
      expect(wrapper.text()).toContain('Enter a port from 1 to 65535.')
    }
    expect(updateEmail).not.toHaveBeenCalled()
    expect(document.activeElement?.id).toBe('email-port')
  })

  it('says why the last email was not delivered, and removes a list', async () => {
    const wrapper = await mountSection(settings({ lastFailure: 'TlsFailed', lastFailureAt: '2026-12-24T08:00:00Z' }))
    expect(wrapper.text()).toContain('No secure connection could be made')
    await buttonByLabel(wrapper, 'Remove Drift').trigger('click')
    expect(wrapper.findAll('[data-test=email-list]')).toHaveLength(0)
    expect(wrapper.get('[data-test=save-bar-count]').text()).toContain('1')
  })
})
