import { createMemoryHistory, createRouter, type Router } from 'vue-router'
import { routes as appRoutes } from '@/router'
import { DOMWrapper, flushPromises, type VueWrapper } from '@vue/test-utils'
import type { PriceRates, Role } from '@/api/types'
import { useAuthStore } from '@/stores/auth'

/** Every rate at nothing. */
export const emptyRates: PriceRates = {
  inputPerMillionUsd: 0, cachedInputPerMillionUsd: 0, outputPerMillionUsd: 0, cacheWriteInputPerMillionUsd: null, audioInputPerMillionUsd: 0,
  audioOutputPerMillionUsd: 0, audioPerMinuteUsd: 0, perImageUsd: 0, perPageUsd: 0, perMegapixelUsd: 0,
}

/** Signs a user with this role in; call it after setActivePinia. */
export function signIn(role: Role): void {
  const auth = useAuthStore()
  auth.user = { isAuthenticated: true, name: 'Test', email: null, roles: [role], departmentCodes: [], sessionExpiresAt: null }
  auth.status = 'authenticated'
}

/** The first button whose visible text contains `text` (icon buttons also carry the icon’s name as text). */
export function button(wrapper: VueWrapper, text: string) {
  const found = wrapper.findAll('button').find((b) => b.text().includes(text))
  if (!found) throw new Error(`No button containing "${text}". Buttons: ${wrapper.findAll('button').map((b) => b.text()).join(' | ')}`)
  return found
}

export function buttonByLabel(wrapper: VueWrapper, label: string) {
  const found = wrapper.find(`button[aria-label="${label}"]`)
  if (!found.exists()) throw new Error(`No button labelled "${label}"`)
  return found
}

/**
 * The open menu of a MenuButton (teleported to the body, out of the wrapper's reach): the last one opened, since a
 * spec that leaves its wrapper mounted can leave an earlier menu open.
 */
export function openMenu(): DOMWrapper<Element> {
  const el = [...document.body.querySelectorAll('[data-test=menu]')].at(-1)
  if (!el) throw new Error('No menu is open')
  return new DOMWrapper(el)
}

/** Opens the ⋯ menu whose name starts with `menuLabel` and chooses the item whose text contains `item`. */
export async function chooseMenuItem(wrapper: VueWrapper, menuLabel: string, item: string): Promise<void> {
  const menu = wrapper.find(`button[aria-haspopup="menu"][aria-label^="${menuLabel}"]`)
  if (!menu.exists()) throw new Error(`No ⋯ menu named "${menuLabel}…"`)
  await menu.trigger('click')
  await flushPromises()
  const items = openMenu().findAll('[role=menuitem]')
  const found = items.find((i) => i.text().includes(item))
  if (!found) throw new Error(`No menu item containing "${item}". Items: ${items.map((i) => i.text()).join(' | ')}`)
  await found.trigger('click')
  await flushPromises()
}

/**
 * A router with one page of the app at its real path (an optional detail parameter included, useListDetail), at
 * `params`; other paths render nothing. For views that read or change their address.
 */
export async function pageRouter(name: string, params: Record<string, string> = {}, query: Record<string, string> = {}): Promise<Router> {
  const record = appRoutes.find((r) => r.name === name)
  if (!record) throw new Error(`no route named ${name}`)
  const blank = { template: '<div />' }
  const router = createRouter({ history: createMemoryHistory(), routes: [{ path: record.path, name, component: blank }, { path: '/:rest(.*)*', component: blank }] })
  await router.push({ name, params, query })
  await router.isReady()
  return router
}

/** Chooses a filter in the filter bar's box as a user does: the filter in the list, then its choice ('' is "All …"), or types its text. */
export async function chooseFilter(wrapper: VueWrapper, key: string, value: string, typed = false): Promise<void> {
  await filterChoices(wrapper, key)
  if (typed) await wrapper.get('[data-test=filter-input]').setValue(value)
  await wrapper.get(`[data-option="${typed ? `${key}-text` : `${key}-${value}`}"]`).trigger('click')
  await flushPromises()
}
/** Opens the choices of one filter in the box and says what they are. */
export async function filterChoices(wrapper: VueWrapper, key: string): Promise<string[]> {
  const input = wrapper.get('[data-test=filter-input]')
  await input.trigger('keydown', { key: 'Escape' })
  await input.trigger('keydown', { key: 'Escape' })
  await input.trigger('click')
  await wrapper.get(`[data-option="filter-${key}"]`).trigger('click')
  return wrapper.findAll('[data-test=filter-popup] [role=option]').map((o) => o.text().replace(/check|\(chosen\)/g, '').trim())
}

/** Chooses one of the period button's periods. */
export async function choosePeriod(wrapper: VueWrapper, period: string): Promise<void> {
  await wrapper.get('[data-test=period]').trigger('click')
  await wrapper.get(`[data-test=period-${period}]`).trigger('click')
  await flushPromises()
}
