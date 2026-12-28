import AxeBuilder from '@axe-core/playwright'
import axe from 'axe-core'
import { expect, test, type Page } from '@playwright/test'
import { chooseMenuItem, login, mutate, openRow, openUserMenu, pages, ready, remove, testKey, testTeam, themeStorageKey, themes, undersizedControls, userMenuButton, watchCsp, listDetailPages, openFirstDetail } from '../helpers'

// The design target is WCAG 2.2 AA. AAA rules (7:1 contrast and so on) are not part of the gate: the old
// high-contrast themes that met them are gone (the target is WCAG 2.2 AA, see docs/accessibility-statement.md).
const tags = [...new Set(axe.getRules().flatMap(rule => rule.tags))]
  .filter(tag => /^wcag(2|21|22)(a|aa)$/.test(tag))

test.afterEach(async ({ page }) => { await page.close() })

async function scan(page: Page, label: string): Promise<void> {
  const result = await new AxeBuilder({ page }).withTags(tags).analyze()
  const failures = result.violations.map(v => ({ id: v.id, targets: v.nodes.map(node => node.target) }))
  expect.soft(failures, `axe: ${label}`).toEqual([])
  // WCAG 2.2 AA target size (SC 2.5.8) is the design target, not 44 px (AAA).
  expect.soft(await undersizedControls(page), `target size (WCAG 2.5.8): ${label}`).toEqual([])
}

async function useTheme(page: Page, theme: string): Promise<void> {
  await page.evaluate(([key, value]) => localStorage.setItem(key, value), [themeStorageKey, theme])
}

for (const theme of themes) {
  test(`every routed page passes the WCAG A/AA axe rules in ${theme}`, async ({ page }) => {
    const csp = watchCsp(page)
    await login(page)
    await useTheme(page, theme)
    for (const path of pages) {
      await ready(page, path)
      await expect(page.locator('html')).toHaveAttribute('data-theme', theme)
      await scan(page, `${theme}: ${path}`)
    }
    expect(csp, 'Content-Security-Policy violations').toEqual([])
  })

  test(`drawers and dialogs pass axe in ${theme}`, async ({ page }) => {
    await login(page)
    await useTheme(page, theme)
    const key = await testKey(page)
    const record = await (await page.request.get(`/api/keys/${key.id}`)).json()
    const { teamId, teamName, departmentName } = await testTeam(page)
    const ruleName = `Browser a11y rule ${crypto.randomUUID().slice(0, 8)}`
    const rule = await (await mutate(page, '/api/routing-rules', {
      name: ruleName, scope: 'Team', scopeIds: [teamId], condition: 'headers["x-e2e"] == "a11y"', targets: [{ model: 'fors/chat-onprem', weight: 1 }],
    })).json()
    const open = async (label: string, trigger: () => Promise<void>, dialogName: string | RegExp) => {
      await trigger()
      const dialog = page.getByRole('dialog', { name: dialogName })
      await expect(dialog).toBeVisible()
      await expect(page.locator('main .animate-spin, dialog .animate-spin')).toHaveCount(0)
      await scan(page, `${theme}: ${label}`)
      await page.keyboard.press('Escape')
      await expect(dialog).toBeHidden()
    }
    try {
      await ready(page, '/keys')
      await openUserMenu(page)
      await scan(page, `${theme}: user menu`)
      await open('your access dialog', () => page.getByRole('menuitem', { name: 'Your access' }).click(), 'Your access')
      await expect(userMenuButton(page)).toBeFocused()
      await open('new key drawer', () => page.getByRole('button', { name: 'New key' }).click(), 'New key')
      await page.getByRole('searchbox', { name: 'Search keys' }).fill(record.name)
      await open('key detail drawer', () => openRow(page, record.name), record.name)

      await ready(page, '/organisation')
      await open('new department drawer', () => page.getByRole('button', { name: 'New department' }).click(), 'New department')
      await open('add team drawer', () => page.getByRole('button', { name: 'Add team' }).click(), 'Add team')
      await open('department email drawer', () => page.getByRole('button', { name: 'Change email notifications' }).click(), 'Email notifications')

      await ready(page, '/routing-rules')
      await open('new rule drawer', () => page.getByRole('button', { name: 'New rule' }).click(), 'New rule')
      await open('test a request dialog', () => page.getByRole('button', { name: 'Test a request' }).click(), 'Test a request')
      await page.getByRole('navigation', { name: 'Routing rules' }).getByRole('button', { name: ruleName }).click()
      await open('change owner dialog', () => chooseMenuItem(page, 'Change owners'), 'Change owners')
      await open('delete rule dialog', () => chooseMenuItem(page, 'Delete…'), 'Delete rule?')

      await ready(page, '/organisation')
      await page.getByRole('navigation', { name: 'Departments' }).getByRole('button', { name: new RegExp(departmentName) }).click()
      const row = page.getByRole('row').filter({ hasText: teamName })
      await open('delete team dialog', () => chooseMenuItem(page, 'Delete team…', row), 'Delete team?')
      await chooseMenuItem(page, 'Delete team…', row)
      await page.getByRole('dialog', { name: 'Delete team?' }).getByRole('button', { name: 'Delete team' }).click()
      const scoped = page.getByRole('dialog', { name: /belongs? to this team/ })
      await expect(scoped).toBeVisible()
      await scan(page, `${theme}: routing rules belong to team dialog`)
      await scoped.getByRole('button', { name: 'Cancel' }).click()
    } finally {
      await remove(page, `/api/routing-rules/${rule.id}`)
      await mutate(page, `/api/keys/${key.id}/revoke`)
    }
  })
}

for (const theme of themes) {
  // Layout rules 10 and 11: every page at phone width, in each theme. Signing in needs the side menu, so the window
  // narrows after it.
  test(`every routed page passes the WCAG A/AA axe rules at 390 px in ${theme}`, async ({ page }) => {
    await login(page)
    await useTheme(page, theme)
    const csp = watchCsp(page)
    await page.setViewportSize({ width: 390, height: 844 })
    for (const path of pages) {
      await ready(page, path)
      await expect(page.locator('html')).toHaveAttribute('data-theme', theme)
      await scan(page, `${theme}, 390 px: ${path}`)
    }
    // A list-and-detail page's item is a page of its own at this width, with a breadcrumb back (layout audit Q1 A).
    for (const [path, list] of listDetailPages) {
      await openFirstDetail(page, path, list)
      await scan(page, `${theme}, 390 px: ${path}, an item`)
    }
    expect(csp, 'Content-Security-Policy violations').toEqual([])
  })

  // Help beside a page, over it on a phone, and over a form; `pages` has Help's own pages.
  test(`Help passes axe while open in ${theme}`, async ({ page }) => {
    await login(page)
    await useTheme(page, theme)
    const help = page.locator('[data-test="help-reader"]')
    for (const [width, height] of [[1280, 900], [390, 844], [320, 640]]) {
      await page.setViewportSize({ width, height })
      await ready(page, '/keys')
      await page.locator('[data-test="page-help"]').click()
      await expect(help.locator('[data-test="markdown"]')).toBeVisible()
      await scan(page, `${theme}, ${width} px: Help open`)
      await help.getByRole('searchbox', { name: 'Search Help' }).fill('budget_exceeded')
      await page.keyboard.press('Enter')
      await expect(help.locator('[data-test="help-results"]')).toBeVisible()
      await scan(page, `${theme}, ${width} px: Help's search results`)
      const overflow = await help.evaluate(e => Math.max(e.scrollWidth - e.clientWidth, document.documentElement.scrollWidth - window.innerWidth))
      expect.soft(overflow, `${width} px: Help scrolls sideways`).toBeLessThanOrEqual(0)

      await ready(page, '/keys')
      await page.getByRole('button', { name: 'New key' }).first().click()
      await page.getByRole('dialog', { name: 'New key' }).getByRole('button', { name: 'Help', exact: true }).click()
      await expect(help.locator('[data-test="markdown"]')).toBeVisible()
      await scan(page, `${theme}, ${width} px: Help in a form`)
    }
  })

  // The shared components in their open states: the ⋯ menu and its phone sheet, the filter box, the period, and
  // the save bar.
  test(`menus, filter chips and the save bar pass axe while open in ${theme}`, async ({ page }) => {
    await login(page)
    await useTheme(page, theme)

    await ready(page, '/organisation')
    await page.getByRole('main').getByRole('button', { name: /^More actions for / }).first().click()
    await expect(page.getByRole('menu')).toBeVisible()
    await scan(page, `${theme}: ⋯ menu`)
    await page.keyboard.press('Escape')

    // A drawer's ⋯ menu opens inside the drawer (a modal dialog), so axe sees it as part of the dialog.
    await ready(page, '/keys')
    await page.getByRole('table').getByRole('row').nth(1).getByRole('button').first().click()
    const drawer = page.getByRole('dialog').last()
    await drawer.getByRole('button', { name: /^More actions for / }).click()
    await expect(drawer.getByRole('menu')).toBeVisible()
    await scan(page, `${theme}: a drawer's ⋯ menu`)
    await page.keyboard.press('Escape')
    await page.keyboard.press('Escape')
    await expect(drawer).toBeHidden()

    // Filters set on each kind of page that has them.
    for (const path of ['/keys?status=Revoked&q=key', '/budgets?scope=Team', '/audit?type=Team&actor=admin', '/providers?tab=models&kind=Chat&q=fake', '/usage?period=90d&endpoint=Embeddings', '/catalog?kind=Chat&q=fors']) {
      await ready(page, path)
      await expect(page.getByRole('search').getByRole('button', { name: /^Remove the .* filter$/ }).first()).toBeVisible()
      await scan(page, `${theme}: the filter row of ${path}`)
    }

    await ready(page, '/pii-incidents?period=custom&category=Email')
    await page.locator('[data-test=period]').click()
    await expect(page.getByLabel('From')).toBeVisible()
    await scan(page, `${theme}: the period's list with custom dates`)
    await page.keyboard.press('Escape')
    await page.locator('[data-test=filter-input]').click()
    await expect(page.getByRole('listbox')).toBeVisible()
    await scan(page, `${theme}: the filter box with its list of filters`)
    await page.keyboard.type('e')
    await expect(page.getByRole('option').first()).toBeVisible()
    await scan(page, `${theme}: the filter box with matches`)

    await ready(page, '/settings/branding')
    const name = page.getByLabel('Organisation name')
    await name.fill(`${await name.inputValue()} (a11y)`)
    const bar = page.getByRole('region', { name: 'Unsaved changes' })
    await expect(bar).toBeVisible()
    await scan(page, `${theme}: save bar`)
    await bar.getByRole('button', { name: 'Discard' }).click()
    await page.getByRole('dialog', { name: /^Discard / }).getByRole('button', { name: 'Discard' }).click()
    await expect(bar).toBeHidden()

    await page.setViewportSize({ width: 390, height: 844 })
    // On a phone a department is a page of its own (layout audit Q1 A): its ⋯ menus are there.
    await openFirstDetail(page, '/organisation', 'Departments')
    await page.getByRole('main').getByRole('button', { name: /^More actions for / }).first().click()
    const sheet = page.getByRole('dialog', { name: /^More actions for / })
    await expect(sheet).toBeVisible()
    await scan(page, `${theme}, 390 px: ⋯ menu sheet`)
    await sheet.getByRole('button', { name: 'Close' }).last().click()
    await ready(page, '/keys')
    // The first row's button: the header's sort buttons are hidden on a phone.
    await page.locator('tbody').getByRole('button').first().click()
    const phoneDrawer = page.getByRole('dialog').last()
    await phoneDrawer.getByRole('button', { name: /^More actions for / }).click()
    const drawerSheet = page.getByRole('dialog', { name: /^More actions for / })
    await expect(drawerSheet).toBeVisible()
    await scan(page, `${theme}, 390 px: a drawer's ⋯ menu as a sheet`)
    await drawerSheet.getByRole('button', { name: 'Close' }).last().click()
    await page.keyboard.press('Escape')
    await ready(page, '/keys?status=Revoked')
    await scan(page, `${theme}, 390 px: the filter row of /keys`)
    await ready(page, '/usage?tab=requests&outcome=errors')
    await scan(page, `${theme}, 390 px: the filter row of /usage`)
    await page.locator('[data-test=filters-open]').click()
    await scan(page, `${theme}, 390 px: the sheet of filters`)
    await page.locator('[data-option=filter-teamId]').click()
    await scan(page, `${theme}, 390 px: the choices of a filter`)
  })
}

// Settings: one section at a time, as in Källa, and the proxy list as chips; scanned with chips in each theme.
test('settings: the section list and the phone picker open a section, and the proxy chips pass axe', async ({ page }) => {
  await login(page)
  for (const theme of themes) {
    await useTheme(page, theme)
    await ready(page, '/settings')
    const field = page.getByLabel('Proxy addresses')
    await field.fill('10.0.0.5')
    await field.press('Enter')
    await field.fill('not-an-address')
    await field.press('Enter')
    await expect(page.locator('[data-test="address-chip"]')).toHaveCount(2)
    await scan(page, `${theme}: /settings with proxy chips`)
    await page.getByRole('button', { name: 'Remove not-an-address' }).click()
    await expect(field).toBeFocused()
    await page.locator('[data-test="save-bar-discard"]').click()
    await page.getByRole('dialog').getByRole('button', { name: 'Discard' }).click()
    await expect(page.locator('[data-test="address-chip"]')).toHaveCount(0)
  }
  await page.getByRole('navigation', { name: 'Settings sections' }).getByRole('link', { name: 'Data retention' }).click()
  await expect(page).toHaveURL(/\/settings\/retention$/)
  await expect(page.getByRole('heading', { name: 'Data retention' })).toBeVisible()
  await page.setViewportSize({ width: 390, height: 844 })
  await page.getByLabel('Section', { exact: true }).selectOption({ label: 'Branding' })
  await expect(page).toHaveURL(/\/settings\/branding$/)
  await expect(page.getByRole('heading', { name: 'Branding' })).toBeVisible()
})

// Each section is a page of its own; `pages` has only the first. Axe at 1 280 and 390 px, reflow at 320 px.
for (const theme of themes) {
  test(`settings: every section passes axe and reflows in ${theme}`, async ({ page }) => {
    await login(page)
    await useTheme(page, theme)
    for (const section of ['retention', 'personal-data', 'request-logging', 'model-prices', 'missing-costs', 'model-availability', 'email', 'alerts', 'branding', 'sign-in', 'version']) {
      await page.setViewportSize({ width: 1280, height: 900 })
      await ready(page, `/settings/${section}`)
      await scan(page, `${theme}: /settings/${section}`)
      await page.setViewportSize({ width: 390, height: 844 })
      await scan(page, `${theme}, 390 px: /settings/${section}`)
      await page.setViewportSize({ width: 320, height: 900 })
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1)
      expect.soft(overflow, `320px: /settings/${section}`).toBe(false)
    }
  })
}

// Layout rule 10: on a phone the primary action spans the header beside a ⋯ that holds the secondary actions.
test('phone headers: the primary action across the width, the secondary ones in a ⋯', async ({ page }) => {
  await login(page)
  await page.setViewportSize({ width: 390, height: 844 })
  for (const [path, primary, secondary, dialog] of [
    ['/routing-rules', 'New rule', 'Test a request', 'Test a request'],
    ['/integrations', 'New integration', 'Add from manifest', /manifest/i],
  ] as const) {
    await ready(page, path)
    const actions = page.locator('[data-test="page-actions"]')
    const header = (await actions.boundingBox())!
    const button = (await actions.getByRole('button', { name: primary }).boundingBox())!
    expect.soft(button.width, `${path}: ${primary} spans the header beside the ⋯`).toBeGreaterThan(header.width - 60)
    await expect(actions.getByRole('button', { name: secondary })).toBeHidden()
    await actions.getByRole('button', { name: 'More actions' }).click()
    await page.locator('[data-test="menu-sheet"]').getByRole('button', { name: secondary }).click()
    await expect(page.getByRole('dialog', { name: dialog })).toBeVisible()
    await page.keyboard.press('Escape')
  }
})

// Layout rule 10: a page's summary tiles are two by two on a phone, not one per row.
test('summary tiles are two by two at 390 px', async ({ page }) => {
  await login(page)
  await page.setViewportSize({ width: 390, height: 844 })
  for (const path of ['/', '/operations', '/pii-incidents']) {
    await ready(page, path)
    const tops = await page.locator('[data-test="summary-tile"]').evaluateAll(tiles => tiles.slice(0, 4).map(t => Math.round(t.getBoundingClientRect().top)))
    expect.soft(tops.length, `${path}: four tiles`).toBe(4)
    expect.soft(new Set(tops).size, `${path}: two rows`).toBe(2)
  }
})

// A table wider than its place scrolls inside its card: no column is cut off without a way to reach it.
test('tables can be scrolled to their last column at 1 024 px', async ({ page }) => {
  await login(page)
  await page.setViewportSize({ width: 1024, height: 900 })
  for (const path of pages) {
    await ready(page, path)
    const cut = await page.locator('[data-test="table-scroll"]').evaluateAll(cards => cards.filter(card => {
      card.scrollLeft = card.scrollWidth
      const table = card.querySelector('table')
      return table !== null && table.getBoundingClientRect().right > card.getBoundingClientRect().right + 1
    }).length)
    expect.soft(cut, `${path}: tables cut off`).toBe(0)
  }
})

// One test per width: every page waits for its content, and twenty pages twice do not fit one test's time.
for (const [width, label] of [[320, 'at 320px'], [640, 'at 200 percent text size']] as const) {
  test(`all pages reflow ${label}`, async ({ page }) => {
    await login(page)
    await page.setViewportSize({ width, height: 900 })
    for (const path of pages) {
      await ready(page, path)
      if (width === 640) await page.evaluate(() => { document.documentElement.style.fontSize = '200%' })
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1)
      expect.soft(overflow, `${width}px: ${path}`).toBe(false)
    }
    for (const [path, list] of listDetailPages) {
      await openFirstDetail(page, path, list)
      if (width === 640) await page.evaluate(() => { document.documentElement.style.fontSize = '200%' })
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1)
      expect.soft(overflow, `${width}px: ${path}, an item`).toBe(false)
    }
  })
}

test('keyboard: landmarks on desktop, skip link on small screens, page heading focus, the user menu', async ({ page }) => {
  await login(page)
  await ready(page, '/')
  await expect(page.getByRole('main')).toHaveCount(1)
  await expect(page.getByRole('navigation', { name: 'Main' })).toBeVisible()

  // Route change moves focus to the page heading.
  await page.getByRole('navigation', { name: 'Main' }).getByRole('link', { name: 'Keys' }).click()
  await expect(page.locator('#page-title')).toBeFocused()

  // The user menu (thekim1/fors#127): an APG menu button. Enter opens it on the first item, the arrows move,
  // Enter chooses a theme and focus returns to the card; Esc closes it and returns focus too.
  const card = userMenuButton(page)
  await expect(card).toHaveAttribute('aria-haspopup', 'menu')
  await card.focus()
  await page.keyboard.press('Enter')
  const menu = page.getByRole('menu', { name: 'Your account' })
  await expect(menu).toBeVisible()
  await expect(card).toHaveAttribute('aria-expanded', 'true')
  await expect(menu.getByRole('menuitemradio', { name: 'Light' })).toBeFocused()
  const before = await page.locator('html').getAttribute('data-theme')
  const next = before === 'dark' ? 'Lumen' : 'Dark'
  await page.keyboard.press('ArrowDown')
  if (next === 'Lumen') await page.keyboard.press('ArrowDown')
  await expect(menu.getByRole('menuitemradio', { name: next })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(menu).toBeHidden()
  await expect(page.locator('html')).toHaveAttribute('data-theme', next.toLowerCase())
  await expect(card).toBeFocused()
  await page.keyboard.press('ArrowDown')
  await expect(menu.getByRole('menuitemradio', { name: next })).toHaveAttribute('aria-checked', 'true')
  await page.keyboard.press('End')
  await expect(menu.getByRole('menuitem', { name: 'Sign out' })).toBeFocused()
  await page.keyboard.press('Escape')
  await expect(menu).toBeHidden()
  await expect(card).toBeFocused()

  // The skip link is part of the mobile layout.
  await page.setViewportSize({ width: 390, height: 800 })
  await ready(page, '/')
  await page.keyboard.press('Tab')
  await expect(page.getByRole('link', { name: 'Skip to main content' })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(page.locator('#main')).toBeFocused()
})

test('forced colours and reduced motion keep a visible focus indicator', async ({ page }) => {
  await login(page)
  await page.emulateMedia({ forcedColors: 'active', reducedMotion: 'reduce' })
  await ready(page, '/keys')
  const focusStyle = await page.getByRole('searchbox', { name: 'Search keys' }).evaluate(element => {
    (element as HTMLElement).focus()
    return getComputedStyle(element).outlineStyle
  })
  expect(focusStyle).not.toBe('none')
  expect(await page.evaluate(() => matchMedia('(prefers-reduced-motion: reduce)').matches)).toBe(true)
  expect(await page.evaluate(() => matchMedia('(forced-colors: active)').matches)).toBe(true)
})
