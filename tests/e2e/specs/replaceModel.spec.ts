import { expect, test, type Page } from '@playwright/test'
import { chooseMenuItem, login, mutate, openRow, ready, remove, testTeam } from '../helpers'

// Close before fixture artifact collection so failed secret flows cannot produce DOM snapshots.
test.afterEach(async ({ page }) => { await page.close() })

async function created(page: Page, path: string, body: unknown) {
  const response = await mutate(page, path, body)
  expect(response.status(), path).toBe(201)
  return response.json()
}

test('a model is replaced after a preview, and a key limited to it can call the new model when the admin chooses so', async ({ page }) => {
  await login(page)
  const suffix = crypto.randomUUID().slice(0, 8)
  const [oldModel, newModel, routeName, keyName] = [`browser-old-${suffix}`, `browser-new-${suffix}`, `browser/replace-${suffix}`, `Browser replace ${suffix}`]
  const { teamId } = await testTeam(page)
  // The demo provider's address (the fake LLM) and what it accepts.
  // On-prem, since only those may have an http address, which it has on the trial stack.
  const demo = (await (await page.request.get('/api/providers')).json()).find((p: { type: string; authMode: string }) => p.type === 'OpenAICompatible' && p.authMode === 'None')
  const undo: string[] = []
  try {
    const provider = await created(page, '/api/providers', {
      name: `browser-r-${suffix}`, type: demo.type, baseUrl: demo.baseUrl, authMode: demo.authMode, residency: 'OnPrem', capabilities: demo.capabilities, timeoutSeconds: 30, isEnabled: true,
    })
    undo.unshift(`/api/providers/${provider.id}?deleteModels=true`)
    const model = (name: string) => created(page, '/api/models', { providerId: provider.id, name, upstreamModel: 'demo', kind: 'Chat', parameterProfile: 'Standard', isEnabled: true })
    const old = await model(oldModel)
    const next = await model(newModel)
    const route = await created(page, '/api/routes', { name: routeName, kind: 'Chat', isEnabled: true, targets: [{ modelId: old.id, priority: 0, weight: 1 }] })
    undo.unshift(`/api/routes/${route.id}`)
    const key = await created(page, '/api/keys', { teamId, name: keyName, allowedModels: [oldModel], allowedResidencies: [], piiPolicy: 'Off' })
    const gateway = (await (await page.request.get('/api/catalog')).json()).gatewayBaseUrl
    const call = async (name: string) =>
      (await page.request.post(`${gateway}/v1/chat/completions`, {
        headers: { Authorization: `Bearer ${key.secret}` },
        data: { model: name, messages: [{ role: 'user', content: 'Synthetic replace check' }], max_tokens: 16 },
      })).status()
    await expect.poll(() => call(oldModel)).toBe(200)
    await expect.poll(() => call(newModel)).toBe(403)

    await ready(page, `/providers?tab=models&q=${oldModel}`)
    await openRow(page, oldModel)
    await chooseMenuItem(page, 'Replace model…', page.getByRole('dialog', { name: 'Edit model' }))
    const dialog = page.getByRole('dialog', { name: `Replace ${oldModel}` })
    await dialog.getByLabel(`Replace ${oldModel} with`).selectOption(next.id)
    await expect(dialog.getByRole('link', { name: routeName })).toBeVisible()
    await expect(dialog.getByRole('link', { name: keyName })).toBeVisible()
    // Still only a preview.
    expect(await call(oldModel)).toBe(200)

    await dialog.getByRole('checkbox', { name: `Also let this key use ${newModel}` }).check()
    await dialog.getByRole('button', { name: 'Replace model' }).click()
    const result = page.getByRole('dialog', { name: `${oldModel} is replaced` })
    await expect(result.getByText(`1 key can now use ${newModel}`)).toBeVisible()
    await expect(result.getByRole('link', { name: routeName })).toBeVisible()
    await expect(result.getByRole('button', { name: 'Close' })).toBeFocused()
    await result.getByRole('button', { name: 'Close' }).click()
    await expect(page.getByRole('dialog')).toHaveCount(0)

    // The gateway reloads by itself.
    await expect.poll(() => call(newModel)).toBe(200)
    await expect.poll(() => call(oldModel)).not.toBe(200)
  } finally {
    for (const path of undo) await remove(page, path)
  }
})
