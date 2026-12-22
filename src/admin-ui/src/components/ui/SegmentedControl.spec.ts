import { mount } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'
import SegmentedControl from './SegmentedControl.vue'

const options = [{ value: 'a', label: 'A' }, { value: 'b', label: 'B', disabled: true }, { value: 'c', label: 'C' }]

describe('SegmentedControl', () => {
  it('cannot choose a disabled option, by click or with the arrow keys', async () => {
    const wrapper = mount(SegmentedControl, { props: { options, modelValue: 'a', label: 'Pick', mode: 'radio' as const } })
    const [a, b, c] = wrapper.findAll('[role=radio]')
    expect(b!.attributes('aria-disabled')).toBe('true')
    await b!.trigger('click')
    expect(wrapper.emitted('update:modelValue')).toBeUndefined()
    await a!.trigger('keydown', { key: 'ArrowRight' })
    await c!.trigger('keydown', { key: 'ArrowRight' })
    expect(wrapper.emitted('update:modelValue')).toEqual([['c'], ['a']])
  })

  it('stays where it is when nothing else can be chosen', async () => {
    const wrapper = mount(SegmentedControl, { props: { options: options.slice(0, 2), modelValue: 'a', label: 'Pick', mode: 'radio' as const } })
    await wrapper.find('[role=radio]').trigger('keydown', { key: 'ArrowRight' })
    expect(wrapper.emitted('update:modelValue')).toBeUndefined()
  })
})
