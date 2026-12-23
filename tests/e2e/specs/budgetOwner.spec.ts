import { expect, test } from '@playwright/test'
import { login, ready } from '../helpers'

test.afterEach(async ({ page }) => { await page.close() })

for (const width of [1280, 390]) {
  test(`the owner of a budget is found by typing, at ${width} px`, async ({ page }) => {
    await login(page)
    await page.setViewportSize({ width, height: 844 })
    await ready(page, '/budgets')
    await page.getByRole('button', { name: 'New budget' }).click()
    const drawer = page.locator('dialog[open]')
    const owner = drawer.getByRole('combobox', { name: 'Team' })
    await owner.click()
    const options = drawer.locator('[data-test=pick-popup] [role=option]')
    const first = (await options.first().locator('span').first().innerText()).split('\n')[0]!
    await owner.fill(first.slice(0, 4))
    await expect(options.first()).toContainText(first)

    // Esc closes the list and keeps the drawer.
    await owner.press('Escape')
    await expect(options).toHaveCount(0)
    await expect(drawer).toBeVisible()
    await expect(owner).toHaveValue('')

    await owner.fill(first)
    await owner.press('Enter')
    await expect(owner).toHaveValue(new RegExp(`^${first.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}`))
    await expect(drawer).toBeVisible()
  })
}
