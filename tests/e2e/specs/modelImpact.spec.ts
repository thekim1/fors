import { expect, test, type Page } from '@playwright/test'
import { chooseMenuItem, login, mutate, openRow, ready, remove } from '../helpers'

test.afterEach(async ({ page }) => { await page.close() })

async function created(page: Page, path: string, body: unknown) {
  const response = await mutate(page, path, body)
  expect(response.status(), path).toBe(201)
  return response.json()
}

test('an admin sees that a route stops before its only model is disabled, and what is in the way of a delete', async ({ page }) => {
  await login(page)
  const suffix = crypto.randomUUID().slice(0, 8)
  const [model, routeName, ruleName] = [`browser-impact-${suffix}`, `browser/route-${suffix}`, `Browser impact ${suffix}`]
  const undo: string[] = []
  try {
    const provider = await created(page, '/api/providers', {
      name: `browser-p-${suffix}`, type: 'OpenAI', baseUrl: 'https://provider.invalid/v1', authMode: 'Bearer', residency: 'Eu', timeoutSeconds: 10, isEnabled: true,
    })
    undo.unshift(`/api/providers/${provider.id}?deleteModels=true`)
    const m = await created(page, '/api/models', { providerId: provider.id, name: model, upstreamModel: 'x', kind: 'Chat', parameterProfile: 'Standard', isEnabled: true })
    const route = await created(page, '/api/routes', { name: routeName, kind: 'Chat', isEnabled: true, targets: [{ modelId: m.id, priority: 0, weight: 1 }] })
    undo.unshift(`/api/routes/${route.id}`)
    // Reaches the model through the route only.
    const rule = await created(page, '/api/routing-rules', {
      name: ruleName, condition: `headers["x-e2e"] == "${suffix}"`, scope: 'Global', isEnabled: true, targets: [{ model: routeName, weight: 1 }],
    })
    undo.unshift(`/api/routing-rules/${rule.id}`)

    await ready(page, `/providers?tab=models&q=${model}`)
    await openRow(page, model)
    const drawer = page.getByRole('dialog', { name: 'Edit model' })
    await expect(drawer.getByRole('region', { name: 'Used by' }).getByRole('link', { name: routeName })).toBeVisible()

    await drawer.getByRole('checkbox', { name: 'Enabled' }).uncheck()
    await drawer.getByRole('button', { name: 'Save changes' }).click()
    const question = page.getByRole('dialog', { name: `Disable ${model}?` })
    await expect(question.getByText('Stops working: every request fails')).toBeVisible()
    await expect(question.getByRole('link', { name: routeName })).toBeVisible()
    await expect(question.getByRole('link', { name: ruleName })).toBeVisible()
    await expect(question.getByRole('button', { name: 'Cancel' })).toBeFocused()
    const enabled = async () => (await (await page.request.get('/api/models')).json()).find((x: { id: string }) => x.id === m.id).isEnabled
    expect(await enabled()).toBe(true)

    await question.getByRole('button', { name: 'Disable model' }).click()
    await expect(drawer).toBeHidden()
    expect(await enabled()).toBe(false)

    // The route and the rule now say it themselves.
    await ready(page, `/routes/${encodeURIComponent(routeName)}`)
    await expect(page.getByText('Requests to this route fail')).toBeVisible()
    await expect(page.getByRole('main').getByText('Model disabled')).toBeVisible()
    await ready(page, `/routing-rules/${rule.id}`)
    await expect(page.getByText('Requests this rule matches fail')).toBeVisible()

    await ready(page, `/providers?tab=models&q=${model}`)
    await openRow(page, model)
    await chooseMenuItem(page, 'Delete model…', drawer)
    const blocked = page.getByRole('dialog', { name: `${model} is still used` })
    await expect(blocked.getByRole('link', { name: routeName })).toBeVisible()
    await expect(blocked.getByRole('button', { name: 'Delete model' })).toHaveCount(0)
  } finally {
    for (const path of undo) await remove(page, path)
  }
})
