import { mount } from '@vue/test-utils'
import { expect, it } from 'vitest'
import DateTimeText from './DateTimeText.vue'

it('reads as one date and time, and can break only between the two', () => {
  const wrapper = mount(DateTimeText, { props: { value: '2026-12-22T10:05:09Z', seconds: true } })
  expect(wrapper.text()).toBe('22 Dec 2026, 11:05:09')
  expect(wrapper.findAll('.whitespace-nowrap').map((s) => s.text())).toEqual(['22 Dec 2026,', '11:05:09'])
})
