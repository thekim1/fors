import { flushPromises, mount } from '@vue/test-utils'
import { describe, expect, it, vi } from 'vitest'
import { reactive, ref } from 'vue'
import NoMatches from './NoMatches.vue'

describe('NoMatches', () => {
  it('names each filter with a button that takes it away, and offers a longer period while there is one', async () => {
    document.body.innerHTML = '<input data-test="filter-input">'
    const query = { filters: reactive<Record<string, string>>({ period: '7d', team: 't1', model: '' }), defaults: {}, active: ref(['team']), clear: vi.fn() }
    const filters = [{ key: 'team', label: 'Team', any: 'All teams', options: [{ value: 't1', label: 'Parks' }] }, { key: 'model', label: 'Model', any: 'All models', options: [] }]
    const wrapper = mount(NoMatches, { props: { what: 'requests', filters, query, longest: '90d' } })
    const buttons = () => wrapper.findAll('button').map((b) => b.text().replace('close', '').trim())
    expect(buttons()).toEqual(['Team: Parks. Remove the team filter', 'Show the last 90 days', 'Clear filters'])
    await wrapper.findAll('button')[1]!.trigger('click')
    expect(query.filters.period).toBe('90d')
    expect(buttons()).not.toContain('Show the last 90 days')
    await wrapper.findAll('button')[0]!.trigger('click')
    await flushPromises()
    expect(query.filters.team).toBe('')
    expect(document.activeElement).toBe(document.querySelector('input'))
  })
})
