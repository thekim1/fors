import { expect, test, type Page } from '@playwright/test'
import { login, mutate, ready, remove } from '../helpers'

test.afterEach(async ({ page }) => { await page.close() })

async function created(page: Page, path: string, body: unknown) {
  const response = await mutate(page, path, body)
  expect(response.status(), path).toBe(201)
  return response.json()
}

/** The Overview with every item shown. Asked for apart from the page: its answer could be the one of the page before, which is gone. */
async function overview(page: Page) {
  await ready(page, '/')
  const count = (await (await page.request.get('/api/attention')).json()).length
  const all = page.getByRole('button', { name: `Show all (${count})` })
  if (count > 3) await all.click()
  await expect(page.locator('#attention-items article')).toHaveCount(count)
}

test('a route whose requests fail is on the Overview, links to the route, and is gone when a target works', async ({ page }) => {
  await login(page)
  const suffix = crypto.randomUUID().slice(0, 8)
  const routeName = `browser/attention-${suffix}`
  // On-prem below, since only those may have an http address, which the demo provider has on the trial stack.
  const demo = (await (await page.request.get('/api/providers')).json()).find((p: { type: string; authMode: string }) => p.type === 'OpenAICompatible' && p.authMode === 'None')
  const undo: string[] = []
  try {
    const provider = await created(page, '/api/providers', {
      name: `browser-a-${suffix}`, type: demo.type, baseUrl: demo.baseUrl, authMode: demo.authMode, residency: 'OnPrem', capabilities: demo.capabilities, timeoutSeconds: 30, isEnabled: true,
    })
    undo.unshift(`/api/providers/${provider.id}?deleteModels=true`)
    const model = await created(page, '/api/models', { providerId: provider.id, name: `browser-attention-${suffix}`, upstreamModel: 'demo', kind: 'Chat', parameterProfile: 'Standard', isEnabled: false })
    const route = await created(page, '/api/routes', { name: routeName, kind: 'Chat', isEnabled: true, targets: [{ modelId: model.id, priority: 0, weight: 1 }] })
    undo.unshift(`/api/routes/${route.id}`)

    await overview(page)
    const card = page.locator('#attention-items article').filter({ hasText: routeName })
    await expect(card).toContainText('every request to the route fails')
    await card.getByRole('button', { name: 'Open route' }).click()
    await expect(page).toHaveURL(new RegExp(`/routes/${encodeURIComponent(routeName)}$`))
    await expect(page.getByRole('main')).toContainText(routeName)

    expect((await mutate(page, `/api/models/${model.id}/enabled`, { enabled: true })).ok()).toBe(true)
    await overview(page)
    await expect(card).toHaveCount(0)
  } finally {
    for (const path of undo) await remove(page, path)
  }
})
