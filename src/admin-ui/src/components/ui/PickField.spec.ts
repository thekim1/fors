import { mount } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'
import PickField from './PickField.vue'

const options = [
  { value: 'a', label: 'Chat app', hint: 'Care · fors-sk-a' },
  { value: 'b', label: 'Archive', hint: 'Records · fors-sk-b' },
  { value: 'c', label: 'Chat app', hint: 'Schools · fors-sk-c' },
]
function field(modelValue = '') {
  const wrapper = mount(PickField, {
    props: { label: 'Key', options, modelValue, 'onUpdate:modelValue': (value: string) => void wrapper.setProps({ modelValue: value }) },
    attachTo: document.body,
  })
  const input = wrapper.get('input')
  const names = () => wrapper.findAll('[role=option]').map((o) => o.text())
  return { wrapper, input, names, value: () => (input.element as HTMLInputElement).value }
}

describe('PickField', () => {
  it('finds a choice by words of its label and hint, and Enter chooses it without sending the form', async () => {
    const { wrapper, input, names, value } = field()
    expect(names()).toEqual([])
    await input.setValue('chat sch')
    expect(names()).toEqual(['Chat appSchools · fors-sk-c'])
    const enter = new KeyboardEvent('keydown', { key: 'Enter', cancelable: true })
    input.element.dispatchEvent(enter)
    await wrapper.vm.$nextTick()
    expect(enter.defaultPrevented).toBe(true)
    expect(wrapper.props('modelValue')).toBe('c')
    expect(value()).toBe('Chat app · Schools · fors-sk-c')
    expect(input.attributes('aria-expanded')).toBe('false')
    wrapper.unmount()
  })

  it('opens on the choice, moves with the arrows, and Esc closes only the list', async () => {
    const { wrapper, input } = field('b')
    await input.trigger('click')
    expect(wrapper.get('[aria-selected=true]').text()).toContain('Archive')
    await input.trigger('keydown', { key: 'ArrowDown' })
    expect(input.attributes('aria-activedescendant')).toBe(wrapper.findAll('[role=option]')[2]!.attributes('id'))
    const esc = new KeyboardEvent('keydown', { key: 'Escape', cancelable: true })
    input.element.dispatchEvent(esc)
    await wrapper.vm.$nextTick()
    expect(esc.defaultPrevented).toBe(true)
    expect(input.attributes('aria-expanded')).toBe('false')
    expect(wrapper.props('modelValue')).toBe('b')
    wrapper.unmount()
  })

  it('keeps the choice when the field is left without a new one, and says when nothing matches', async () => {
    const { wrapper, input, value } = field('a')
    await input.setValue('payroll')
    expect(wrapper.text()).toContain('Nothing is called “payroll”.')
    await input.trigger('blur')
    expect(value()).toBe('Chat app · Care · fors-sk-a')
    expect(wrapper.props('modelValue')).toBe('a')
    wrapper.unmount()
  })
})
