import { describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import type { Department } from '@/api/types'
import TeamFormDrawer from './TeamFormDrawer.vue'

const createTeam = vi.fn()
const createBudget = vi.fn()
const push = vi.fn()
vi.mock('@/api', () => ({ api: { teams: { create: (...a: unknown[]) => createTeam(...a) }, budgets: { create: (...a: unknown[]) => createBudget(...a) } } }))
vi.mock('vue-router', async (original) => ({ ...(await original<typeof import('vue-router')>()), useRouter: () => ({ push }) }))

describe('TeamFormDrawer', () => {
  it('takes a budget as amounts are written in Sweden: a space between thousands and a decimal comma', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)
    createTeam.mockResolvedValue({ id: 't1', name: 'Mottagning', departmentName: 'Socialtjänst' })
    createBudget.mockResolvedValue({})
    const wrapper = mount(TeamFormDrawer, {
      props: { open: true, team: null, departments: [{ id: 'd1', name: 'Socialtjänst' } as Department] },
      global: { plugins: [pinia], stubs: { UiDrawer: { template: '<div><slot /><slot name="footer" /></div>' } } },
    })
    await wrapper.get('#team-name').setValue('Mottagning')
    await wrapper.get('#team-budget').setValue('noll')
    await wrapper.get('form').trigger('submit')
    expect(wrapper.text()).toContain('Enter a budget above 0')
    expect(createTeam).not.toHaveBeenCalled()

    await wrapper.get('#team-budget').setValue('10 000,50')
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(createBudget).toHaveBeenCalledWith(expect.objectContaining({ scope: 'Team', scopeId: 't1', limitUsd: 10000.5 }))

    await wrapper.findAll('button').find((b) => b.text().includes('Create key'))!.trigger('click')
    expect(push).toHaveBeenCalledWith({ name: 'keys', query: { newFor: 't1' } })
  })
})
