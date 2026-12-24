import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import type { RetentionSettings } from '@/api/types'
import { inlineOverlay } from '@/test/fixtures'
import { button } from '@/test/helpers'
import RetentionSection from './RetentionSection.vue'

const retention = vi.fn()
const updateRetention = vi.fn()
const runRetention = vi.fn()
vi.mock('@/api', () => ({
  api: {
    settings: {
      retention: (...a: unknown[]) => retention(...a),
      updateRetention: (...a: unknown[]) => updateRetention(...a),
      runRetention: (...a: unknown[]) => runRetention(...a),
    },
  },
}))

const settings = (overrides: Partial<RetentionSettings> = {}): RetentionSettings => ({
  version: 1,
  usageRetentionDays: 365,
  auditRetentionDays: 365,
  usageRetainedFrom: null,
  nextUsageCutoff: '2025-10-01T00:00:00+02:00',
  nextAuditCutoff: '2025-10-12T00:00:00Z',
  enabled: true,
  nextRunAt: '2026-10-13T01:00:00Z',
  running: false,
  lastRunAt: null,
  lastRunDeleted: null,
  lastRunError: null,
  ...overrides,
})

async function mountCard(initial: RetentionSettings) {
  setActivePinia(createPinia())
  retention.mockResolvedValue(initial)
  const wrapper = mount(RetentionSection, { global: { stubs: { UiDialog: inlineOverlay } } })
  await flushPromises()
  return wrapper
}

beforeEach(() => {
  for (const fn of [retention, updateRetention, runRetention]) fn.mockReset()
})

describe('RetentionSection', () => {
  it('shows the settings, what will be removed and the last run', async () => {
    const wrapper = await mountCard(settings({ usageRetainedFrom: '2025-09-01T00:00:00+02:00', lastRunAt: '2026-10-12T01:00:00Z', lastRunDeleted: 1234 }))
    expect((wrapper.find('#retention-usage').element as HTMLInputElement).value).toBe('365')
    expect((wrapper.find('#retention-audit').element as HTMLInputElement).value).toBe('365')
    expect(wrapper.text()).toContain('Usage records are kept from')
    expect(wrapper.text()).toMatch(/1\s?234 rows removed/)
    expect(wrapper.text()).toContain('Next run')
    expect(wrapper.text()).toContain('Kept as monthly totals')
  })

  it('saves both periods after confirmation', async () => {
    const wrapper = await mountCard(settings())
    await wrapper.find('#retention-usage').setValue('180')
    await wrapper.find('#retention-audit').setValue('730')
    updateRetention.mockResolvedValue(settings({ usageRetentionDays: 180, auditRetentionDays: 730 }))
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(wrapper.text()).toContain('older than 180 days')
    await button(wrapper, 'Save retention').trigger('click')
    await flushPromises()
    expect(updateRetention).toHaveBeenCalledWith(180, 730, 1)
  })

  it('keeps the audit log for ever when ticked', async () => {
    const wrapper = await mountCard(settings())
    await wrapper.findAll('label').find((l) => l.text().startsWith('Keep the audit log for ever'))!.find('input').setValue(true)
    expect(wrapper.find('#retention-audit').exists()).toBe(false)
    updateRetention.mockResolvedValue(settings({ auditRetentionDays: null, nextAuditCutoff: null }))
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(wrapper.text()).toContain('Audit entries are kept for ever.')
    await button(wrapper, 'Save retention').trigger('click')
    await flushPromises()
    expect(updateRetention).toHaveBeenCalledWith(365, null, 1)
  })

  it.each(['30', '4000', 'abc'])('refuses %s days before asking', async (days) => {
    const wrapper = await mountCard(settings())
    await wrapper.find('#retention-usage').setValue(days)
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(wrapper.text()).toContain('Enter a whole number of days from 90')
    expect(wrapper.text()).not.toContain('Change data retention?')
  })

  it('starts a run and shows it as running', async () => {
    const wrapper = await mountCard(settings())
    runRetention.mockResolvedValue(settings())
    await button(wrapper, 'Run now').trigger('click')
    await flushPromises()
    expect(runRetention).toHaveBeenCalled()
    expect(wrapper.text()).toContain('Running now')
  })

  it('shows a failed run', async () => {
    const wrapper = await mountCard(settings({ lastRunAt: '2026-10-12T01:00:00Z', lastRunError: 'PostgresException (SQL state 42501)' }))
    expect(wrapper.text()).toContain('failed (PostgresException (SQL state 42501))')
  })

  it('counts unsaved changes in the save bar, asks through it and puts the saved values back on Discard', async () => {
    const wrapper = await mountCard(settings())
    expect(wrapper.find('[data-test=save-bar]').exists()).toBe(false)
    await wrapper.find('#retention-usage').setValue('180')
    expect(wrapper.get('[data-test=save-bar-count]').text()).toBe('1 unsaved change')
    // Keeping the audit log for ever replaces its days: one answer, one change.
    await wrapper.findAll('label').find((l) => l.text().startsWith('Keep the audit log for ever'))!.find('input').setValue(true)
    expect(wrapper.get('[data-test=save-bar-count]').text()).toBe('2 unsaved changes')
    expect(wrapper.emitted('dirty')).toEqual([[true]])

    await wrapper.get('[data-test=save-bar-save]').trigger('click')
    expect(wrapper.text()).toContain('Change data retention?')
    await button(wrapper, 'Cancel').trigger('click')

    await wrapper.get('[data-test=save-bar-discard]').trigger('click')
    expect(wrapper.text()).toContain('Discard 2 unsaved changes?')
    await wrapper.findAll('[data-test=confirm]').at(-1)!.trigger('click')
    await flushPromises()
    expect((wrapper.find('#retention-usage').element as HTMLInputElement).value).toBe('365')
    expect(wrapper.find('#retention-audit').exists()).toBe(true)
    expect(wrapper.find('[data-test=save-bar]').exists()).toBe(false)
    expect(wrapper.emitted('dirty')).toEqual([[true], [false]])
    expect(updateRetention).not.toHaveBeenCalled()
  })

  it('keeps what is being edited while a run is followed', async () => {
    vi.useFakeTimers()
    try {
      const wrapper = await mountCard(settings())
      runRetention.mockResolvedValue(settings())
      await button(wrapper, 'Run now').trigger('click')
      await flushPromises()
      expect(wrapper.text()).toContain('Running now')
      await wrapper.find('#retention-usage').setValue('200')
      retention.mockResolvedValue(settings({ running: false, lastRunAt: '2026-10-12T01:00:00Z', lastRunDeleted: 3 }))
      await vi.advanceTimersByTimeAsync(3000)
      await flushPromises()
      expect(wrapper.text()).toContain('3 rows removed')
      expect((wrapper.find('#retention-usage').element as HTMLInputElement).value).toBe('200')
      expect(wrapper.get('[data-test=save-bar-count]').text()).toBe('1 unsaved change')
    } finally {
      vi.useRealTimers()
    }
  })
})
