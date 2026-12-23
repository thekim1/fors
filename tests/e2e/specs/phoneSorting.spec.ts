import { expect, test } from '@playwright/test'
import { login, ready } from '../helpers'

test.afterEach(async ({ page }) => { await page.close() })

test('a list can be sorted on a phone, and the keyboard does not reach the hidden column headers', async ({ page }) => {
  await login(page)
  await page.setViewportSize({ width: 390, height: 844 })
  await ready(page, '/providers?tab=models')
  const names = () => page.locator('tbody th span.font-medium').allInnerTexts()
  const before = await names()
  expect(before.length).toBeGreaterThan(1)

  await page.getByRole('button', { name: 'Ascending. Sort descending' }).click()
  await expect(page.getByRole('button', { name: 'Descending. Sort ascending' })).toBeVisible()
  expect((await names())[0]).not.toBe(before[0])

  const sort = page.getByLabel('Sort by')
  await sort.selectOption({ label: 'Provider' })
  await expect(sort).toHaveValue('provider')
  expect(await page.locator('thead button:visible').count()).toBe(0)
})
