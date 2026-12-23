import AxeBuilder from '@axe-core/playwright'
import { expect, test } from '@playwright/test'
import { login, ready, testKey } from '../helpers'

test.afterEach(async ({ page }) => { await page.close() })

test('the search finds a key by its name and opens it in the list, also on a phone', async ({ page }) => {
  await login(page)
  const { id } = await testKey(page)
  const key = await (await page.request.get(`/api/keys/${id}`)).json() as { name: string; prefix: string }

  for (const viewport of [{ width: 1280, height: 800 }, { width: 390, height: 844 }]) {
    await page.setViewportSize(viewport)
    await ready(page, '/')
    await page.keyboard.press('Control+k')
    const search = page.getByRole('combobox', { name: 'Search pages, keys and models' })
    await search.fill(key.name)
    const match = page.getByRole('option').filter({ hasText: key.prefix })
    await expect(match).toHaveCount(1)
    const result = await new AxeBuilder({ page }).include('dialog[open]').analyze()
    expect(result.violations.map((v) => v.id)).toEqual([])
    await search.press('Enter')
    await expect(page).toHaveURL(new RegExp(`/keys\\?q=${key.prefix}`))
    await expect(page.locator('tbody').getByText(key.name)).toBeVisible()
  }
})
