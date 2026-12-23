import { expect, test, type Page } from '@playwright/test'
import { login, mixedRows, mutate, pages, ready, remove, testTeam } from '../helpers'

test.afterEach(async ({ page }) => { await page.close() })

// The UI kit (docs/admin-ui.md): controls that stand together are equally high, and at least 44 px on a phone.
const widths = [{ width: 1280, height: 900 }, { width: 390, height: 844 }]

// Read again until it holds: some pages build another layout when the window gets narrow, and the controls of the old one
// can disappear while they are measured.
const settled = expect.configure({ soft: true, timeout: 3_000 })

async function check(page: Page, label: string): Promise<void> {
  for (const size of widths) {
    await page.setViewportSize(size)
    await settled.poll(() => mixedRows(page), `${label} at ${size.width} px`).toEqual([])
    if (size.width > 400) continue
    await settled.poll(() => page.locator('main .btn:visible, main .field-input:visible, main [data-control]:visible')
      .evaluateAll(all => all.filter(e => !e.closest('.sr-only') && e.getBoundingClientRect().height < 43.5).map(e => (e.textContent ?? '').trim().slice(0, 30) || e.id)),
    `${label}: lower than 44 px on a phone`).toEqual([])
  }
  await page.setViewportSize(widths[0]!)
}

for (const half of [0, 1]) {
  test(`every page has rows of equally high controls (${half + 1} of 2)`, async ({ page }) => {
    await login(page)
    for (const path of pages.filter((_, i) => i % 2 === half)) {
      await ready(page, path)
      await check(page, path)
    }
  })
}

test('forms and dialogs have rows of equally high controls', async ({ page }) => {
  await login(page)
  await ready(page, '/routing-rules')
  await page.getByRole('button', { name: 'New rule', exact: true }).click()
  const rule = page.getByRole('dialog', { name: 'New rule', exact: true })
  await rule.getByRole('button', { name: 'Add condition' }).click()
  await rule.getByRole('button', { name: 'Add target' }).click()
  await rule.getByRole('button', { name: 'Add fallback' }).click()
  await check(page, 'new rule')
  await page.setViewportSize(widths[0]!)

  await ready(page, '/routing-rules')
  await page.getByRole('button', { name: 'Test a request' }).click()
  const request = page.getByRole('dialog', { name: 'Test a request' })
  await request.getByText('Headers and request parameters').click()
  await request.getByRole('button', { name: 'Add header' }).click()
  await check(page, 'test a request')

  await ready(page, '/keys')
  await page.getByRole('button', { name: 'New key' }).click()
  await expect(page.getByRole('dialog', { name: 'New key' })).toBeVisible()
  await check(page, 'new key')
})

test('the notice about a rule without an owner is as high as the scope switch beside it', async ({ page }) => {
  await login(page)
  const { teamId } = await testTeam(page)
  const rule = await (await mutate(page, '/api/routing-rules', {
    name: `Browser sizes ${crypto.randomUUID().slice(0, 8)}`, scope: 'Team', scopeIds: [teamId], condition: 'headers["x-e2e"] == "sizes"', targets: [{ model: 'fors/chat-onprem', weight: 1 }],
  })).json()
  try {
    await remove(page, `/api/teams/${teamId}?routingRules=deactivate`)
    await ready(page, '/routing-rules')
    await expect(page.getByRole('button', { name: 'Show', exact: true })).toBeVisible()
    await check(page, 'routing rules with a rule that needs an owner')
  } finally {
    await remove(page, `/api/routing-rules/${rule.id}`)
  }
})
