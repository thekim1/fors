import { expect, test } from '@playwright/test'
import { login, ready } from '../helpers'

test.afterEach(async ({ page }) => { await page.close() })

// The Usage page (docs/admin-ui.md, "Usage dashboard"): a filter stands above everything it changes.
test('a filter in the bar changes the totals, the list and the export; the outcome only the list', async ({ page }) => {
  await login(page)
  // A model nothing asks for: whatever the demo data holds, the figures are zero.
  await ready(page, `/usage?tab=requests&model=none-${crypto.randomUUID()}`)
  const totals = page.locator('[data-test=usage-totals] [data-test=summary-tile-value]')
  await expect(totals).toHaveCount(4)
  await expect(totals.first()).toHaveText('0')
  await expect(page.locator('[data-test=request-count]')).toHaveText('0 requests')
  await expect(page.getByRole('link', { name: 'Export CSV' })).toHaveAttribute('href', /[?&]model=none-/)

  await page.getByLabel('Outcome').selectOption('errors')
  await expect(page).toHaveURL(/outcome=errors/)
  await expect(page.getByRole('heading', { name: 'Failed requests' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Export CSV' })).not.toHaveAttribute('href', /outcome|errors/)
})

test('the dashboard shows figures for all errors and for requests no provider handled', async ({ page }) => {
  await login(page)
  for (const filter of ['outcome=errors', 'provider=-']) {
    const answer = page.waitForResponse(r => r.url().includes('/api/usage/metrics'))
    await ready(page, `/usage?${filter}`)
    expect((await answer).status(), filter).toBe(200)
    // The demo data may have none of them: the page then says so instead of showing empty charts.
    await expect(page.getByRole('heading', { name: 'Cost', exact: true }).or(page.getByRole('heading', { name: 'No requests match these filters' }))).toBeVisible()
  }
})
