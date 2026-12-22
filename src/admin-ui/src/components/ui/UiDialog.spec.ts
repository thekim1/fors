import { describe, expect, it } from 'vitest'
import { mount } from '@vue/test-utils'
import UiDialog from './UiDialog.vue'

HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) { this.open = true }
HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) { this.open = false }

const open = (fill: boolean) =>
  mount(UiDialog, { props: { open: true, title: 'Models', fill }, slots: { default: '<ul></ul>', actions: '<button>Add</button>' }, attachTo: document.body })

describe('UiDialog', () => {
  it('scrolls as a whole, and with `fill` only between its title and its buttons', () => {
    const plain = open(false)
    expect(plain.get('dialog').classes()).toContain('overflow-auto')
    expect(plain.find('[data-test=dialog-body]').exists()).toBe(false)
    plain.unmount()

    const filled = open(true)
    expect(filled.get('dialog').classes()).toContain('overflow-hidden')
    const body = filled.get('[data-test=dialog-body]')
    expect(body.classes()).toEqual(expect.arrayContaining(['overflow-y-auto', 'relative', 'min-h-0', 'flex-1']))
    expect(body.find('ul').exists()).toBe(true)
    expect(body.find('h2').exists() || body.find('button').exists()).toBe(false)
    filled.unmount()
  })
})
