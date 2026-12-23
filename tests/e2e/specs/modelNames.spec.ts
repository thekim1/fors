import { expect, test, type Page } from '@playwright/test'
import { login, mutate, ready, remove, testTeam } from '../helpers'

// Close before fixture artifact collection so failed secret flows cannot produce DOM snapshots.
test.afterEach(async ({ page }) => { await page.close() })

async function created(page: Page, path: string, body: unknown) {
  const response = await mutate(page, path, body)
  expect(response.status(), path).toBe(201)
  return response.json()
}

test('a name a second provider gets is confirmed first, and rules and keys keep their model', async ({ page }) => {
  await login(page)
  const suffix = crypto.randomUUID().slice(0, 8)
  const [first, second, model] = [`browser-a-${suffix}`, `browser-b-${suffix}`, `browser-model-${suffix}`]
  const { teamId } = await testTeam(page)
  // The demo provider's address (the fake LLM) and what it accepts.
  // On-prem, since only those may have an http address, which it has on the trial stack.
  const demo = (await (await page.request.get('/api/providers')).json()).find((p: { type: string; authMode: string }) => p.type === 'OpenAICompatible' && p.authMode === 'None')
  const provider = (name: string) => ({
    name, type: demo.type, baseUrl: demo.baseUrl, authMode: demo.authMode, residency: 'OnPrem', capabilities: demo.capabilities, timeoutSeconds: 30, isEnabled: true,
  })
  const undo: string[] = []
  try {
    const a = await created(page, '/api/providers', provider(first))
    undo.unshift(`/api/providers/${a.id}?deleteModels=true`)
    const b = await created(page, '/api/providers', provider(second))
    undo.unshift(`/api/providers/${b.id}?deleteModels=true`)
    await created(page, '/api/models', { providerId: a.id, name: model, upstreamModel: 'demo', kind: 'Chat', parameterProfile: 'Standard', isEnabled: true })
    const rule = await created(page, '/api/routing-rules', {
      name: `Browser names ${suffix}`, condition: `headers["x-e2e"] == "${suffix}"`, scope: 'Global', isEnabled: true, targets: [{ model, weight: 1 }],
    })
    undo.unshift(`/api/routing-rules/${rule.id}`)
    const key = await created(page, '/api/keys', { teamId, name: `Browser names ${suffix}`, allowedModels: [model], allowedResidencies: [], piiPolicy: 'Off' })
    const gateway = (await (await page.request.get('/api/catalog')).json()).gatewayBaseUrl
    const call = async (name: string) =>
      (await page.request.post(`${gateway}/v1/chat/completions`, {
        headers: { Authorization: `Bearer ${key.secret}` },
        data: { model: name, messages: [{ role: 'user', content: 'Synthetic model name check' }], max_tokens: 16 },
      })).status()
    await expect.poll(() => call(model)).toBe(200)

    await ready(page, '/providers?tab=models')
    await page.getByRole('button', { name: 'New model' }).click()
    const drawer = page.getByRole('dialog', { name: 'New model' })
    await drawer.locator('#model-provider').selectOption(b.id)
    await drawer.locator('#model-name').fill(model)
    await drawer.locator('#model-upstream').fill('demo')
    await drawer.getByRole('button', { name: 'Create model' }).click()

    // Cancelling changes nothing.
    const question = page.getByRole('dialog', { name: `Another provider already has ${model}` })
    await expect(question).toContainText(`${first}/${model}`)
    await expect(question).toContainText('1 routing rule and 1 key will name the provider')
    await question.getByRole('button', { name: 'Cancel' }).click()
    await expect(question).toBeHidden()
    expect(await call(model)).toBe(200)

    await drawer.getByRole('button', { name: 'Create model' }).click()
    await question.getByRole('button', { name: 'Use the name anyway' }).click()
    await expect(question).toBeHidden()
    await expect(drawer).toBeHidden()

    const saved = await (await page.request.get(`/api/routing-rules/${rule.id}`)).json()
    expect(saved.targets.map((t: { model: string }) => t.model)).toEqual([`${first}/${model}`])
    expect(saved.missingModels).toEqual([])
    // The gateway reloads by itself. Then the plain name is refused, and the key still allows only the model it had.
    await expect.poll(() => call(model)).toBe(400)
    await expect.poll(() => call(`${first}/${model}`)).toBe(200)
    expect(await call(`${second}/${model}`)).toBe(403)
  } finally {
    for (const path of undo) await remove(page, path)
  }
})
