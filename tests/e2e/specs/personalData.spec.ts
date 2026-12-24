import { expect, test } from '@playwright/test'
import { confirmDialog, login, mutate, ready, replace, testTeam } from '../helpers'

test.afterEach(async ({ page }) => { await page.close() })

test('a filter of the administrators’ own: tried, saved, blocks at the gateway and shows in PII incidents', async ({ page }) => {
  await login(page)
  const marker = crypto.randomUUID().slice(0, 8)
  const name = `Ärende ${marker}`
  const { teamId } = await testTeam(page)
  const keyResponse = await mutate(page, '/api/keys', { teamId, name: `Browser pii ${marker}`, allowedModels: [], allowedResidencies: [], piiPolicy: 'Block' })
  expect(keyResponse.status()).toBe(201)
  const key = await keyResponse.json()
  const { gatewayBaseUrl } = await (await page.request.get('/api/catalog')).json()
  const before = await (await page.request.get('/api/settings/personal-data')).json()
  const call = (content: string) => page.request.post(`${gatewayBaseUrl}/v1/chat/completions`, {
    headers: { Authorization: `Bearer ${key.secret}` },
    data: { model: 'fors/chat-standard', messages: [{ role: 'user', content }], max_tokens: 16 },
  }).then(async response => response.ok() ? 'ok' : (await response.json()).error.code)
    .catch(() => { throw new Error('Synthetic gateway request failed; request details suppressed') })
  try {
    expect(await call(`Synthetic case ${marker}/12`)).toBe('ok')
    expect(await call('Synthetic fixture 19121212-1212')).toBe('pii_blocked')

    await ready(page, '/settings/personal-data')
    await page.getByRole('button', { name: 'Add filter' }).click()
    const filter = page.locator('[data-test=pii-filter]').last()
    await filter.getByLabel('Name').fill(name)
    await filter.getByLabel('Replaced with').fill('CASE')
    await filter.getByLabel('Pattern').fill(`${marker}/(\\d`)
    await filter.getByLabel('When it matches').selectOption('Detect')

    // A pattern that is refused is marked and gets focus.
    await page.getByRole('button', { name: 'Save changes' }).click()
    await expect(filter.getByLabel('Pattern')).toBeFocused()
    await expect(filter.getByLabel('Pattern')).toHaveAttribute('aria-invalid', 'true')
    await filter.getByLabel('Pattern').fill(`${marker}/\\d+`)

    await page.getByLabel('Text', { exact: true }).fill(`Case ${marker}/12 for 19121212-1212`)
    await page.getByRole('button', { name: 'Test', exact: true }).click()
    await expect(page.locator('[data-test=pii-test-redacted]')).toHaveText('Case [CASE] for [PERSONNUMMER]')

    await page.getByRole('button', { name: 'Save changes' }).click()
    await expect(page.locator('[data-test=save-bar-count]')).toBeHidden()
    await expect.poll(() => call(`Synthetic case ${marker}/12`), { timeout: 30_000 }).toBe('pii_blocked')

    await expect.poll(async () => (await (await page.request.get(`/api/usage/pii-incidents?category=${encodeURIComponent(name)}`)).json()).total, { timeout: 30_000 }).toBeGreaterThan(0)
    await ready(page, `/pii-incidents?category=${encodeURIComponent(name)}`)
    await expect(page.locator('[data-testid=pii-counts]')).toContainText(name)

    await ready(page, '/settings/personal-data')
    await page.getByRole('button', { name: `Remove ${name}` }).click()
    await page.getByRole('button', { name: 'Discard' }).click()
    await confirmDialog(page, /discard/i, /discard/i)
    await expect(page.getByRole('button', { name: `Remove ${name}` })).toBeVisible()
  } finally {
    // The filters are gateway-wide: leave them as they were.
    await replace(page, '/api/settings/personal-data', { filters: before.filters, exceptions: before.exceptions })
    await mutate(page, `/api/keys/${key.key.id}/revoke`)
    key.secret = ''
  }
})
