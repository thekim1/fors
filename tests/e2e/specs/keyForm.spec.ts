import { expect, test } from '@playwright/test'
import { chooseMenuItem, login, mutate, openRow, ready, takeSecret, testTeam } from '../helpers'

// Close before fixture artifact collection so failed secret flows cannot produce DOM snapshots.
test.afterEach(async ({ page }) => { await page.close() })

test('a key is made with team, name and models on one screen, and an error in the closed section opens it', async ({ page }) => {
  await login(page)
  await page.setViewportSize({ width: 1440, height: 1000 })
  await ready(page, '/keys')
  await page.getByRole('button', { name: 'New key' }).click()
  const drawer = page.getByRole('dialog', { name: 'New key' })
  await drawer.getByRole('checkbox', { name: 'Allow all models' }).uncheck()
  // The whole field, not only its edge, and without a scroll: nothing here scrolls it into view.
  for (const field of [drawer.getByLabel('Team', { exact: true }), drawer.getByLabel('Name', { exact: true }), drawer.getByLabel('Expiry date'), drawer.getByLabel('Search models'), drawer.getByRole('group', { name: 'Allowed models' }), drawer.getByRole('button', { name: 'Create key' })]) {
    await expect(field).toBeInViewport({ ratio: 1 })
  }
  expect(await drawer.locator('form').evaluate((form) => {
    let el: Element | null = form
    while (el && el.scrollHeight <= el.clientHeight + 1) el = el.parentElement
    return el === null || el.scrollTop === 0
  })).toBe(true)

  const advanced = drawer.locator('[data-test=advanced]')
  const tokens = drawer.getByLabel('Tokens per minute')
  await advanced.locator('summary').click()
  await tokens.fill('0')
  await advanced.locator('summary').click()
  await expect(tokens).toBeHidden()
  await drawer.getByLabel('Team', { exact: true }).selectOption({ index: 1 })
  await drawer.getByLabel('Name', { exact: true }).fill('Never created')
  await drawer.getByRole('checkbox', { name: 'Allow all models' }).check()
  await drawer.getByRole('button', { name: 'Create key' }).click()
  await expect(tokens).toBeFocused()
  await expect(tokens).toBeInViewport({ ratio: 1 })
  await expect(drawer).toContainText('Tokens per minute must be a whole number of 1 or more.')
})

test('Duplicate makes a new key with the same settings and its own secret', async ({ page }) => {
  await login(page)
  const name = `browser-dup-${crypto.randomUUID().slice(0, 8)}`
  const { teamId } = await testTeam(page)
  const settings = {
    description: 'Synthetic', allowedModels: ['fors/demo-fallback'], allowedProviders: [], allowedResidencies: ['OnPrem', 'Eu'], piiPolicy: 'Block', requestsPerMinute: 7,
    tokensPerMinute: 9000, maxConcurrentRequests: 2, requireMaxResidency: true, requestPolicy: { maxOutputTokens: 500 }, expiresAt: '2098-05-20T12:00:00Z',
  }
  const source = await mutate(page, '/api/keys', { teamId, name, ...settings })
  expect(source.status()).toBe(201)
  const first = await source.json()
  let copyId: string | null = null
  try {
    await ready(page, '/keys')
    await page.getByRole('searchbox', { name: 'Search keys' }).fill(name)
    await openRow(page, name)
    await chooseMenuItem(page, 'Duplicate', page.getByRole('dialog', { name }))
    const drawer = page.getByRole('dialog', { name: `Duplicate ${name}` })
    await expect(drawer.getByLabel('Name', { exact: true })).toHaveValue(`${name} (copy)`)
    const answer = page.waitForResponse((r) => r.url().endsWith('/api/keys') && r.request().method() === 'POST')
    await drawer.getByRole('button', { name: 'Create key' }).click()
    const copy = (await (await answer).json()).key
    copyId = copy.id
    expect(await takeSecret(page) === first.secret).toBe(false)
    const { expiresAt, ...same } = settings
    expect(copy).toMatchObject({ ...same, teamId, name: `${name} (copy)`, status: 'Active' })
    expect(copy.expiresAt.slice(0, 10)).toBe(expiresAt.slice(0, 10))
  } finally {
    for (const id of [first.key.id, copyId]) if (id) await mutate(page, `/api/keys/${id}/revoke`)
  }
})
