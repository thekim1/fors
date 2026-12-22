import { flushPromises, mount } from '@vue/test-utils'
import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '@/api/client'
import { inlineOverlay } from '@/test/fixtures'
import ImpactDialog from './ImpactDialog.vue'

describe('ImpactDialog', () => {
  it('links to what stands in the way when the server refuses', async () => {
    const refusal = new ApiError(409, 'DELETE', {
      code: 'in_use', detail: 'The model is used.', routes: [{ id: 'r1', name: 'chat' }], routingRules: [{ id: 'q1', name: 'Premium' }],
    })
    const wrapper = mount(ImpactDialog, {
      props: { open: true, change: 'delete', of: 'model', name: 'old', impact: null, action: vi.fn().mockRejectedValue(refusal) },
      global: { stubs: { UiDialog: inlineOverlay } },
    })
    await wrapper.get('[data-test=confirm]').trigger('click')
    await flushPromises()
    expect(wrapper.text()).toContain('The model is used.')
    expect(wrapper.findAll('a').map((a) => a.attributes('href'))).toEqual(['/routes/chat', '/routing-rules/q1'])
  })
})
