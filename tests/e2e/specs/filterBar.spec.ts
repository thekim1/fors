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

test('a chip is as wide as what it says, not as its longest option', async ({ page }) => {
  await login(page)
  await ready(page, '/usage')
  const chip = page.locator('[data-test="chip-Period"]')
  const select = chip.locator('select')
  const width = async () => (await chip.boundingBox())!.width
  await select.selectOption({ label: 'Last 24 hours' })
  const long = await width()
  await select.selectOption({ label: 'Custom…' })
  await expect.poll(width).toBeLessThan(long)
  // Nothing of the value is cut off.
  for (const text of ['Last 30 days', 'This month', 'Last 7 days']) {
    await select.selectOption({ label: text })
    const cut = await select.evaluate((el: HTMLSelectElement) => {
      const style = getComputedStyle(el)
      const canvas = document.createElement('canvas').getContext('2d')!
      canvas.font = style.font
      const room = el.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight)
      return canvas.measureText(el.selectedOptions[0]!.text).width - room
    })
    expect(cut, text).toBeLessThanOrEqual(0)
  }
})

test('keyboard: add a filter, choose, and remove it, with focus always on a control', async ({ page }) => {
  await login(page)
  await ready(page, '/usage')
  const add = page.getByRole('button', { name: 'Add filter' })
  await add.focus()
  await page.keyboard.press('Enter')
  await expect(page.getByRole('menuitem', { name: 'Key' })).toBeFocused()
  await page.keyboard.press('End')
  await expect(page.getByRole('menuitem', { name: 'Endpoint' })).toBeFocused()
  await page.keyboard.press('Enter')
  const endpoint = page.locator('[data-test="chip-Endpoint"] select')
  await expect(endpoint).toBeFocused()
  await page.keyboard.press('ArrowDown')
  await page.keyboard.press('Enter')
  await expect(page).toHaveURL(/endpoint=/)
  await expect(endpoint).toBeFocused()

  await page.keyboard.press('Tab')
  await expect(page.getByRole('button', { name: 'Remove the endpoint filter' })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(page).not.toHaveURL(/endpoint=/)
  await expect(page.locator('[data-test="chip-Endpoint"]')).toHaveCount(0)
  await expect(add).toBeFocused()
})

test('an address with filters shows each of them, also those under Add filter; Clear filters takes them away', async ({ page }) => {
  await login(page)
  await ready(page, '/usage?outcome=ProviderError&endpoint=Embeddings&provider=-')
  for (const [chip, value] of [['Outcome', 'ProviderError'], ['Endpoint', 'Embeddings'], ['Provider', '-']] as const) {
    await expect(page.locator(`[data-test="chip-${chip}"] select`)).toHaveValue(value)
  }
  await page.getByRole('button', { name: 'Clear filters' }).click()
  await expect(page).toHaveURL(/\/usage$/)
  await expect(page.locator('[data-test="chip-Outcome"]')).toHaveCount(0)
  await expect(page.locator('[data-test="chip-Department"] select, [data-test="chip-Period"] select').first()).toBeFocused()
})

test('on a phone the filters are in a sheet, and the button says how many are set', async ({ page }) => {
  await login(page)
  await page.setViewportSize({ width: 390, height: 844 })
  await ready(page, '/keys?status=Active')
  const open = page.locator('[data-test=filters-open]')
  await expect(open).toHaveText('Filters (1)')
  await open.click()
  const sheet = page.getByRole('dialog', { name: 'Filters' })
  await sheet.locator('[data-test="chip-Used"] select').selectOption('unused')
  await expect(page).toHaveURL(/used=unused/)
  await sheet.getByRole('button', { name: 'Clear filters' }).click()
  await expect(page).toHaveURL(/\/keys$/)
  await page.keyboard.press('Escape')
  await expect(sheet).toBeHidden()
  await expect(open).toBeFocused()
  await expect(open).toHaveText('Filters')
})
