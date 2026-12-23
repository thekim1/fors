import { flushPromises, mount } from '@vue/test-utils'
import { describe, expect, it, vi } from 'vitest'
import Pagination from './Pagination.vue'

/** A list above the pages, with its top this far from the top of the window. */
function mountUnder(top: number) {
  const list = document.createElement('div')
  list.getBoundingClientRect = () => ({ top }) as DOMRect
  list.scrollIntoView = vi.fn()
  const place = document.createElement('div')
  document.body.append(list, place)
  const wrapper = mount(Pagination, { props: { page: 1, pageSize: 25, total: 60, label: 'Pages' }, attachTo: place })
  list.after(wrapper.element)
  return { list, wrapper, next: wrapper.findAll('button')[1]! }
}

describe('Pagination', () => {
  it('goes to the top of the list after a click, when the top is out of view', async () => {
    const { list, wrapper, next } = mountUnder(-900)
    next.element.dispatchEvent(new MouseEvent('click', { detail: 1, bubbles: true }))
    await flushPromises()
    expect(wrapper.emitted('update:page')).toEqual([[2]])
    expect(list.scrollIntoView).toHaveBeenCalledWith({ block: 'start' })
  })

  it('stays where it is with the keyboard, and when the top is in view', async () => {
    const keyboard = mountUnder(-900)
    keyboard.next.element.dispatchEvent(new MouseEvent('click', { detail: 0, bubbles: true }))
    const inView = mountUnder(80)
    inView.next.element.dispatchEvent(new MouseEvent('click', { detail: 1, bubbles: true }))
    await flushPromises()
    expect(keyboard.list.scrollIntoView).not.toHaveBeenCalled()
    expect(inView.list.scrollIntoView).not.toHaveBeenCalled()
  })
})
