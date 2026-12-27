import { expect, test } from '@playwright/test'
import { login, ready, watchCsp } from '../helpers'

test('Help opens beside the page, follows it, and gives the focus back', async ({ page }) => {
  const csp = watchCsp(page)
  await page.setViewportSize({ width: 1440, height: 900 })
  await login(page, 'viewer')
  await ready(page, '/usage')
  const button = page.locator('[data-test="page-help"]')
  await button.click()
  const panel = page.getByRole('complementary', { name: 'Help' })
  await expect(panel.getByRole('heading', { level: 3, name: 'Usage, Dashboard tab', exact: true })).toBeVisible()

  // Another page of the console: the panel is about that one, and stays open.
  await page.getByRole('navigation', { name: 'Main' }).getByRole('link', { name: /^Catalogue/ }).click()
  await expect(panel.getByRole('heading', { level: 3, name: 'Catalogue', exact: true })).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)

  // A result opens in the panel at its section, the page beside it stays, and Back returns.
  await panel.getByRole('searchbox', { name: 'Search Help' }).fill('why does a routing rule not apply?')
  await page.keyboard.press('Enter')
  await panel.locator('[data-test="help-results"]').getByRole('link', { name: 'Routing rules: A rule does not apply' }).click()
  await expect(panel.getByRole('heading', { name: 'A rule does not apply', exact: true })).toBeFocused()
  await expect(page).toHaveURL(/\/catalog$/)
  await panel.getByRole('button', { name: 'Back' }).click()
  await expect(panel.getByRole('heading', { level: 3, name: 'Catalogue', exact: true })).toBeVisible()

  await page.keyboard.press('Escape')
  await expect(panel).toBeHidden()
  await expect(button).toBeFocused()
  expect(csp, 'Content-Security-Policy violations').toEqual([])
})

test('Help as pages: contents, a Swedish search, sections and links', async ({ page }) => {
  const csp = watchCsp(page)
  await login(page, 'viewer')
  await ready(page, '/help')
  await page.locator('[data-test="help-contents"]').getByRole('link', { name: 'Budgets & alerts', exact: true }).click()
  await expect(page).toHaveURL(/\/help\/pages\/budgets$/)
  await expect(page.locator('#page-title')).toHaveText('Budgets & alerts')
  await expect(page.locator('#page-title')).toBeFocused()

  await page.getByRole('searchbox', { name: 'Search Help' }).fill('nyckeln har slutat fungera')
  await page.getByRole('button', { name: 'Search', exact: true }).click()
  await page.locator('[data-test="help-results"]').getByRole('link', { name: 'Keys', exact: true }).click()
  await expect(page.locator('#page-title')).toHaveText('Keys')
  // The words searched for are in no address.
  expect(page.url()).toMatch(/\/help\/pages\/keys$/)

  await page.locator('[data-test="help-sections"]').getByRole('link', { name: 'When something looks wrong', exact: true }).click()
  await expect(page).toHaveURL(/#when-something-looks-wrong$/)
  await expect(page.getByRole('heading', { name: 'When something looks wrong', exact: true })).toBeInViewport()
  expect(csp, 'Content-Security-Policy violations').toEqual([])
})

test('Help in a form opens at the field and keeps what was typed', async ({ page }) => {
  await login(page)
  await page.setViewportSize({ width: 390, height: 844 })
  await ready(page, '/keys')
  await page.getByRole('button', { name: 'New key' }).first().click()
  const form = page.getByRole('dialog', { name: 'New key' })
  await form.getByLabel('Name', { exact: true }).fill('Meeting notes')
  await form.getByLabel('Expiry date').focus()
  await form.getByRole('button', { name: 'Help', exact: true }).click()
  await expect(form.getByRole('heading', { name: 'Expiry date', exact: true })).toBeFocused()

  // Esc closes Help, not the form.
  await page.keyboard.press('Escape')
  await expect(form.locator('[data-test="help-reader"]')).toBeHidden()
  await expect(form.getByLabel('Expiry date')).toBeFocused()
  await expect(form.getByLabel('Name', { exact: true })).toHaveValue('Meeting notes')
})
