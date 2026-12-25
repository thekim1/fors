import { beforeEach, describe, expect, it } from 'vitest'
import { mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { useBrandingStore } from '@/stores/branding'
import BrandMark from './BrandMark.vue'

function withLogo(logoUrl: string | null): void {
  useBrandingStore().set({ organisationName: '', logoUrl, updatedAt: null })
}

describe('the mark at the top of the console', () => {
  beforeEach(() => setActivePinia(createPinia()))

  it('is Fors’s mark in the colour of the text around it when the organisation has no logo, and is not read out', () => {
    const mark = mount(BrandMark).get('svg')
    expect(mark.attributes()).toMatchObject({ viewBox: '0 0 64 64', fill: 'currentColor', 'aria-hidden': 'true' })
    expect(mark.classes().filter(c => c.startsWith('text-'))).toEqual([]) // a colour of its own would stay in high contrast
  })

  it('is the organisation’s logo when it has one', () => {
    withLogo('/bff/branding/logo?v=abc')
    const wrapper = mount(BrandMark)
    expect(wrapper.get('img').attributes()).toMatchObject({ src: '/bff/branding/logo?v=abc', alt: '' })
    expect(wrapper.find('svg').exists()).toBe(false)
  })

  it('is Fors’s mark again when the logo cannot be loaded, until there is a new logo', async () => {
    withLogo('/bff/branding/logo?v=abc')
    const wrapper = mount(BrandMark)
    await wrapper.get('img').trigger('error')
    expect(wrapper.find('img').exists()).toBe(false)
    expect(wrapper.find('svg').exists()).toBe(true)
    withLogo('/bff/branding/logo?v=def')
    await wrapper.vm.$nextTick()
    expect(wrapper.get('img').attributes('src')).toBe('/bff/branding/logo?v=def')
  })
})
