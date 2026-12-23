import { expect, test } from '@playwright/test'
import { login, ready } from '../helpers'

test.afterEach(async ({ page }) => { await page.close() })

// The filter bar (docs/admin-ui.md, layout rule 2): the same on every page, and never in the way of the list.
const filtered = ['/usage', '/usage?tab=requests', '/pii-incidents', '/keys', '/catalog', '/providers', '/providers?tab=models', '/budgets', '/audit', '/operations/stability']

test('with nothing set, the filters take one line, and at most two on a phone', async ({ page }) => {
  await login(page)
  for (const path of filtered) {
    await ready(page, path)
    const bar = page.locator('[data-test=filters]')
    for (const [width, height, most] of [[1280, 900, 36], [390, 844, 44 + 8 + 44]] as const) {
      await page.setViewportSize({ width, height })
      // The bar changes to its phone form when the media query's event arrives, just after the resize.
      await expect.poll(async () => Math.round((await bar.boundingBox())!.height), { message: `${path} at ${width} px` }).toBeLessThanOrEqual(most)
    }
    await page.setViewportSize({ width: 1280, height: 900 })
  }
})

test('keyboard: find a filter by typing, choose it, change it and take it away, with focus always on a control', async ({ page }) => {
  await login(page)
  await ready(page, '/usage')
  const field = page.getByRole('combobox', { name: 'Add a filter' })
  await field.focus()
  await page.keyboard.type('embeddings')
  await expect(page.getByRole('option', { name: 'Embeddings' }).first()).toBeVisible()
  await expect(field).toHaveAttribute('aria-activedescendant', /.+/)
  while (!/Embeddings/.test((await page.locator('[role=option][aria-selected=true]').textContent())!)) await page.keyboard.press('ArrowDown')
  await page.keyboard.press('Enter')
  await expect(page).toHaveURL(/endpoint=Embeddings|model=/)
  await expect(field).toBeFocused()
  await page.keyboard.press('Backspace')
  await expect(page).not.toHaveURL(/endpoint=|model=/)

  // Without a text: the filters, then the choices of one.
  await page.keyboard.press('ArrowDown')
  await expect(page.getByRole('option', { name: /^Department/ })).toHaveAttribute('aria-selected', 'true')
  await page.keyboard.press('ArrowUp')
  await expect(page.getByRole('option', { name: /^Endpoint/ })).toHaveAttribute('aria-selected', 'true')
  await page.keyboard.press('Enter')
  await expect(page.getByRole('combobox', { name: 'Search endpoints' })).toBeFocused()
  await page.keyboard.press('ArrowDown')
  await page.keyboard.press('Enter')
  await expect(page).toHaveURL(/endpoint=ChatCompletions/)
  await page.keyboard.press('Shift+Tab')
  // In the filter box: a filter without matches is also named, with its own button, where the figures would be.
  await expect(page.getByRole('search').getByRole('button', { name: 'Remove the endpoint filter' })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(page).not.toHaveURL(/endpoint=/)
  await expect(field).toBeFocused()
})

test('an address with filters shows each of them; Clear filters takes them away and leaves the period', async ({ page }) => {
  await login(page)
  await ready(page, '/usage?outcome=ProviderError&endpoint=Embeddings&provider=-&period=90d')
  for (const [chip, value] of [['Outcome', 'Provider error'], ['Endpoint', 'Embeddings'], ['Provider', 'No provider (refused)']] as const) {
    await expect(page.locator(`[data-test="chip-${chip}"]`)).toContainText(value)
  }
  await page.locator('[data-test=filters] [data-test=clear-filters]').click()
  await expect(page).toHaveURL(/\/usage\?period=90d$/)
  await expect(page.locator('[data-test="chip-Outcome"]')).toHaveCount(0)
  await expect(page.locator('[data-test=filter-input]')).toBeFocused()
})

test('custom dates are used when both are chosen and the button is pressed', async ({ page }) => {
  await login(page)
  await ready(page, '/usage')
  await page.locator('[data-test=period]').click()
  const dialog = page.getByRole('dialog', { name: 'Period' })
  await dialog.getByLabel('From').fill('2026-10-01')
  await dialog.getByLabel('To').fill('2026-10-07')
  await expect(page).toHaveURL(/\/usage$/)
  await dialog.getByRole('button', { name: 'Use these dates' }).click()
  await expect(page).toHaveURL(/period=custom&from=2026-10-01&to=2026-10-07/)
  await expect(page.locator('[data-test=period]')).toContainText('1–7 Oct')
  await expect(page.locator('[data-test=period]')).toBeFocused()
})

test('on a phone the filters are in a sheet, and the page shows the ones that are set', async ({ page }) => {
  await login(page)
  await page.setViewportSize({ width: 390, height: 844 })
  await ready(page, '/keys?status=Active')
  await expect(page.locator('[data-test="chip-Status"]')).toContainText('Active')
  const open = page.locator('[data-test=filters-open]')
  await open.click()
  const sheet = page.locator('dialog[open]')
  await expect(sheet.getByRole('heading', { name: 'Filters', level: 2 })).toBeFocused()
  await sheet.locator('[data-option=filter-used]').click()
  await expect(sheet.getByRole('heading', { name: 'Used', level: 2 })).toBeFocused()
  await sheet.locator('[data-option=used-unused]').click()
  await expect(page).toHaveURL(/used=unused/)
  await sheet.getByRole('button', { name: 'Clear filters' }).click()
  await expect(page).toHaveURL(/\/keys$/)
  await page.keyboard.press('Escape')
  await expect(sheet).toHaveCount(0)
  await expect(open).toBeFocused()
})

test('the address of an open key opens it again after a reload, and closing it leaves the filters', async ({ page }) => {
  await login(page)
  await ready(page, '/keys?status=Active')
  await page.locator('tbody tr').first().getByRole('button').click()
  await expect(page).toHaveURL(/status=Active&key=/)
  const drawer = page.locator('dialog[open]')
  const name = await drawer.getByRole('heading', { level: 2 }).innerText()
  await page.reload()
  await expect(drawer.getByRole('heading', { level: 2, name })).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(drawer).toHaveCount(0)
  await expect(page).toHaveURL(/\/keys\?status=Active$/)
})
