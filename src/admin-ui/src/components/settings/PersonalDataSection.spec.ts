import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { ApiError } from '@/api/client'
import type { PiiSettings } from '@/api/types'
import { inlineOverlay } from '@/test/fixtures'
import { button, buttonByLabel } from '@/test/helpers'
import PersonalDataSection from './PersonalDataSection.vue'

const personalData = vi.fn()
const updatePersonalData = vi.fn()
const testPersonalData = vi.fn()
vi.mock('@/api', () => ({
  api: {
    settings: {
      personalData: (...a: unknown[]) => personalData(...a),
      updatePersonalData: (...a: unknown[]) => updatePersonalData(...a),
      testPersonalData: (...a: unknown[]) => testPersonalData(...a),
    },
  },
}))

const CASE = { name: 'Diarienummer', pattern: String.raw`\bKS-\d{4}/\d{5}\b`, placeholder: 'DIARIENUMMER', mode: 'Detect' as const }
const settings = (overrides: Partial<PiiSettings> = {}): PiiSettings => ({ version: 1, builtIn: ['Personnummer', 'Email'], filters: [CASE], exceptions: ['info@umea.se'], updatedAt: null, ...overrides })

async function mountSection(initial = settings()) {
  setActivePinia(createPinia())
  personalData.mockResolvedValue(initial)
  const wrapper = mount(PersonalDataSection, { attachTo: document.body, global: { stubs: { UiDialog: inlineOverlay } } })
  await flushPromises()
  return wrapper
}

beforeEach(() => {
  document.body.innerHTML = ''
  for (const mock of [personalData, updatePersonalData, testPersonalData]) mock.mockReset()
})

describe('PersonalDataSection', () => {
  it('shows what is always looked for, the filters and the exceptions', async () => {
    const wrapper = await mountSection()
    expect(wrapper.text()).toContain('Personal identity number, Email address.')
    expect(wrapper.findAll('[data-test=pii-filter]')).toHaveLength(1)
    expect((wrapper.get('#pii-exceptions').element as HTMLTextAreaElement).value).toBe('info@umea.se')
  })

  it('adds a filter that only records until told otherwise, and saves everything together', async () => {
    const wrapper = await mountSection()
    await button(wrapper, 'Add filter').trigger('click')
    const added = wrapper.findAll('[data-test=pii-filter]')[1]!
    const [name, placeholder, pattern] = added.findAll('input')
    expect(document.activeElement).toBe(name!.element)
    await name!.setValue(' Projekt ')
    await placeholder!.setValue('PROJEKT')
    await pattern!.setValue('projekt falk')
    await wrapper.get('#pii-exceptions').setValue('info@umea.se\n\n 090-16 10 00 ')
    expect(wrapper.emitted('dirty')).toEqual([[true]])

    const sent = { filters: [CASE, { name: 'Projekt', pattern: 'projekt falk', placeholder: 'PROJEKT', mode: 'RecordOnly' }], exceptions: ['info@umea.se', '090-16 10 00'] }
    updatePersonalData.mockResolvedValue(settings({ ...sent, updatedAt: '2026-12-24T08:00:00Z' } as Partial<PiiSettings>))
    await wrapper.get('[data-test=personal-data-form]').trigger('submit')
    await flushPromises()
    expect(updatePersonalData).toHaveBeenCalledWith({ ...sent, version: 1 })
    expect(wrapper.emitted('dirty')).toEqual([[true], [false]])
  })

  it('shows a refusal at its field and moves there', async () => {
    const wrapper = await mountSection(settings({ filters: [CASE, { ...CASE, name: 'Lucka' }] }))
    updatePersonalData.mockRejectedValue(new ApiError(400, 'PUT', { title: 'Invalid', errors: { 'Filters[1].Pattern': ['Too slow.'] } } as never))
    await wrapper.get('[data-test=personal-data-form]').trigger('submit')
    await flushPromises()
    const pattern = wrapper.findAll('[data-test=pii-filter]')[1]!.findAll('input')[2]!
    expect(pattern.attributes('aria-invalid')).toBe('true')
    expect(document.activeElement).toBe(pattern.element)
    expect(wrapper.text()).toContain('Too slow.')
  })

  it('removes a filter and keeps focus in the page', async () => {
    const wrapper = await mountSection()
    await buttonByLabel(wrapper, 'Remove Diarienummer').trigger('click')
    await flushPromises()
    expect(wrapper.findAll('[data-test=pii-filter]')).toHaveLength(0)
    expect(document.activeElement?.id).toBe('pii-filter-add')
  })

  it('tries the unsaved filters on a text, and forgets the answer when something changes', async () => {
    const wrapper = await mountSection()
    testPersonalData.mockResolvedValue({ matches: [{ category: 'Personnummer', value: '900101-1234', recordOnly: false }, { category: 'Projekt', value: 'falk', recordOnly: true }], redacted: '[PERSONNUMMER] falk' })
    await wrapper.get('#pii-test-text').setValue('900101-1234 falk')
    await wrapper.findAll('form')[1]!.trigger('submit')
    await flushPromises()
    expect(testPersonalData).toHaveBeenCalledWith({ text: '900101-1234 falk', filters: [CASE], exceptions: ['info@umea.se'] })
    expect(wrapper.get('[data-test=pii-test-result]').text()).toContain('Personal identity number: 900101-1234')
    expect(wrapper.get('[data-test=pii-test-result]').text()).toContain('Projekt: falk (recorded only)')
    expect(wrapper.get('[data-test=pii-test-redacted]').text()).toBe('[PERSONNUMMER] falk')
    await wrapper.get('#pii-exceptions').setValue('')
    expect(wrapper.find('[data-test=pii-test-result]').exists()).toBe(false)
  })
})
