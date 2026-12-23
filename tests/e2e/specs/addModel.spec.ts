import { expect, test, type Page } from '@playwright/test'
import { login, mutate, ready, remove, testTeam } from '../helpers'

// Close before fixture artifact collection so failed secret flows cannot produce DOM snapshots.
test.afterEach(async ({ page }) => { await page.close() })

async function created(page: Page, path: string, body: unknown) {
  const response = await mutate(page, path, body)
  expect(response.status(), path).toBe(201)
  return response.json()
}

test('a discovered model with a price answers at once, and one without waits until it is switched on', async ({ page }) => {
  await login(page)
  const suffix = crypto.randomUUID().slice(0, 8)
  const name = `browser-add-${suffix}`
  const { teamId } = await testTeam(page)
  // The demo provider's address (the fake LLM, which lists its models without prices) and what it accepts.
  // On-prem, since only those may have an http address, which it has on the trial stack.
  const demo = (await (await page.request.get('/api/providers')).json()).find((p: { type: string; authMode: string }) => p.type === 'OpenAICompatible' && p.authMode === 'None')
  const undo: string[] = []
  try {
    const provider = await created(page, '/api/providers', {
      name, type: demo.type, baseUrl: demo.baseUrl, authMode: demo.authMode, residency: 'OnPrem', capabilities: demo.capabilities, timeoutSeconds: 30, isEnabled: true,
    })
    undo.unshift(`/api/providers/${provider.id}?deleteModels=true`)
    const key = await created(page, '/api/keys', { teamId, name, allowedProviders: [name], allowedModels: [], allowedResidencies: [], piiPolicy: 'Off' })
    const gateway = (await (await page.request.get('/api/catalog')).json()).gatewayBaseUrl
    const call = async (model: string) =>
      (await page.request.post(`${gateway}/v1/chat/completions`, {
        headers: { Authorization: `Bearer ${key.secret}` },
        data: { model: `${name}/${model}`, messages: [{ role: 'user', content: 'Synthetic add model check' }], max_tokens: 16 },
      })).status()

    await ready(page, '/providers?tab=models')
    await page.getByRole('button', { name: 'Discover models' }).click()
    const dialog = page.getByRole('dialog', { name: 'Discover models' })
    await dialog.getByLabel('Provider', { exact: true }).selectOption(provider.id)
    const row = (model: string) => dialog.getByRole('listitem').filter({ has: page.getByRole('checkbox', { name: `Select ${model}`, exact: true }) })
    for (const model of ['fake-chat', 'fake-claude']) await row(model).getByRole('checkbox', { name: `Select ${model}` }).check()

    // No price: switched off. With one entered: switched on.
    const starts = (model: string) => row(model).getByRole('checkbox', { name: 'Switched on when added' })
    await expect(starts('fake-chat')).not.toBeChecked()
    await row('fake-chat').getByRole('button', { name: 'Edit' }).click()
    await row('fake-chat').getByLabel('Input', { exact: true }).fill('1')
    await row('fake-chat').getByLabel('Output', { exact: true }).fill('2')
    await expect(starts('fake-chat')).toBeChecked()
    await expect(row('fake-claude')).toContainText('the cost of its requests is not counted')
    await expect(dialog).toContainText('1 of 2 will be added switched off.')
    await dialog.getByRole('button', { name: 'Add 2 selected' }).click()

    const added = (model: string) => dialog.locator(`[data-test="added-${model}"]`)
    await expect(added('fake-chat')).toContainText('Switched on')
    await expect(added('fake-claude')).toContainText('the cost of its requests is not counted')
    // The gateway reloads by itself.
    await expect.poll(() => call('fake-chat')).toBe(200)
    expect(await call('fake-claude')).not.toBe(200)

    await added('fake-claude').getByRole('button', { name: 'Switch on' }).click()
    await expect(added('fake-claude')).toContainText('Switched on')
    await expect.poll(() => call('fake-claude')).toBe(200)
    await dialog.getByRole('button', { name: 'Done' }).click()
    await expect(dialog).toBeHidden()
  } finally {
    for (const path of undo) await remove(page, path)
  }
})
