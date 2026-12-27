import { execFileSync } from 'node:child_process'
import { readFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { join } from 'node:path'
import { expect, type BrowserContext, type Locator, type Page } from '@playwright/test'

type Role = 'gateway-admin' | 'department-admin' | 'viewer'
const sessions = new Map<Role, Awaited<ReturnType<BrowserContext['cookies']>>>()
let nextAdminRequest = 0
// Keeps the single browser worker below the real 120 requests/minute limit. A stack with a higher limit needs no pause.
const adminPauseMs = Number(process.env.E2E_ADMIN_PAUSE_MS ?? 600)

async function paceAdminRequest(): Promise<void> {
  const slot = Math.max(Date.now(), nextAdminRequest)
  nextAdminRequest = slot + adminPauseMs
  await new Promise(resolve => setTimeout(resolve, Math.max(0, slot - Date.now())))
}

/** A generated parameter of the AppHost (its user secrets), or the environment variable that replaces it. Never log the value. */
export function appHostSecret(parameter: string, variable: string): string {
  if (process.env[variable]) return process.env[variable]!
  const directory = process.env.APPDATA
    ? join(process.env.APPDATA, 'Microsoft', 'UserSecrets')
    : join(homedir(), '.microsoft', 'usersecrets')
  const secrets = JSON.parse(readFileSync(join(directory, 'fors-apphost-dev', 'secrets.json'), 'utf8').replace(/^\uFEFF/, ''))
  const value: unknown = secrets[`Parameters:${parameter}`]
  if (typeof value !== 'string' || !value) throw new Error(`Start the AppHost to generate development credentials, or set ${variable}.`)
  return value
}

function developmentPassword(): string {
  return appHostSecret('dev-user-password', 'E2E_PASSWORD')
}

const appHost = join(import.meta.dirname, '..', '..', 'src', 'Fors.AppHost', 'Fors.AppHost.csproj')

function aspire(...args: string[]): string {
  return execFileSync('aspire', [...args, '--apphost', appHost, '--non-interactive'], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'], timeout: 60_000 })
}

/**
 * The setup code the admin API last wrote to its output (`… Setup code: XXXXX-…`), read with `aspire logs adminapi`, or
 * E2E_SETUP_CODE; null when there is none. Never log it or put it in an assertion message.
 */
export function setupCode(): string | null {
  if (process.env.E2E_SETUP_CODE) return process.env.E2E_SETUP_CODE
  const codes = [...aspire('logs', 'adminapi').matchAll(/Setup code: ([0-9A-Z]{5}(?:-[0-9A-Z]{5,6}){4})/g)]
  return codes.length ? codes[codes.length - 1][1] : null
}

/** The bundled Keycloak's realm as the AppHost publishes it (`aspire describe`), or E2E_OIDC_AUTHORITY. */
export function keycloakAuthority(): string {
  if (process.env.E2E_OIDC_AUTHORITY) return process.env.E2E_OIDC_AUTHORITY
  const described = JSON.parse(aspire('describe', '--format', 'json'))
  const resources: { name?: string; urls?: { url?: string; isInternal?: boolean }[] }[] = Array.isArray(described) ? described : described.resources
  // Not the management endpoint (internal): the one the realm is served on.
  const url = resources.find(resource => resource.name?.startsWith('keycloak'))?.urls?.find(candidate => !candidate.isInternal)?.url
  if (!url) throw new Error('No keycloak resource in the running AppHost: set E2E_OIDC_AUTHORITY.')
  return `${url.replace(/\/$/, '')}/realms/fors`
}

/** Sets a secret field's value without a locator fill, which a failed assertion would show in its call log. */
export async function typeSecret(field: Locator, value: string): Promise<void> {
  await field.evaluate((element, text) => {
    const input = element as HTMLInputElement
    input.value = text
    input.dispatchEvent(new Event('input', { bubbles: true }))
  }, value)
}

export async function login(page: Page, role: Role = 'gateway-admin'): Promise<void> {
  await page.route('**/api/**', async route => {
    await paceAdminRequest()
    await route.continue()
  })
  const cached = sessions.get(role)
  if (cached) {
    await page.context().addCookies(cached)
    // A test that signs out ends the cached session on the server: sign in again then.
    if (!((await (await page.request.get('/bff/user')).json()).roles ?? []).includes(role)) sessions.delete(role)
  }
  if (sessions.has(role)) {
    await page.goto('/')
  } else {
    await page.goto('/')
    await page.getByRole('link', { name: 'Sign in', exact: true }).click()
    await page.locator('#username').fill(role)
    // evaluate keeps the password out of locator call logs if a later assertion fails.
    await page.locator('#password').evaluate((element, password) => {
      const input = element as HTMLInputElement
      input.value = password
      input.dispatchEvent(new Event('input', { bubbles: true }))
    }, developmentPassword())
    await page.locator('#kc-login').click()
    await page.waitForURL(url => url.origin === new URL(process.env.ADMIN_UI_URL ?? 'https://localhost:5173').origin)
    await expect(page.getByRole('navigation', { name: 'Main' })).toBeVisible()
    sessions.set(role, await page.context().cookies())
  }
  const user = await page.request.get('/bff/user')
  expect(user.ok()).toBe(true)
  expect((await user.json()).roles).toContain(role)
}

/** Clicks a button in the open dialog or drawer with the given accessible name and waits for it to close. */
export async function confirmDialog(page: Page, dialogName: string | RegExp, buttonName: string | RegExp): Promise<void> {
  const dialog = page.getByRole('dialog', { name: dialogName })
  await expect(dialog).toBeVisible()
  await dialog.getByRole('button', { name: buttonName, exact: typeof buttonName === 'string' }).click()
  await expect(dialog).toBeHidden()
}

/** Reads the show-once secret, ticks the acknowledgement and closes the dialog. */
export async function takeSecret(page: Page): Promise<string> {
  const dialog = page.getByRole('dialog', { name: 'Copy your secret now' })
  await expect(dialog).toBeVisible()
  const secret = (await dialog.getByTestId('secret').textContent())!.trim()
  await page.keyboard.press('Escape')
  await expect(dialog, 'the secret dialog must not close before it is acknowledged').toBeVisible()
  await dialog.getByRole('checkbox', { name: /stored the secret/ }).check()
  await dialog.getByRole('button', { name: 'Done', exact: true }).click()
  await expect(dialog).toBeHidden()
  return secret
}

async function send(page: Page, method: 'POST' | 'PUT' | 'DELETE', path: string, body?: unknown) {
  const csrf = (await page.context().cookies()).find(cookie => cookie.name === 'XSRF-TOKEN')?.value
  if (!csrf) throw new Error('Missing browser CSRF cookie')
  if (path.startsWith('/api/')) await paceAdminRequest()
  return page.request.fetch(path, { method, data: body, headers: { 'X-Requested-With': 'XMLHttpRequest', 'X-XSRF-TOKEN': decodeURIComponent(csrf) } })
}

export const mutate = (page: Page, path: string, body?: unknown) => send(page, 'POST', path, body)
export const replace = (page: Page, path: string, body: unknown) => send(page, 'PUT', path, body)
export const remove = (page: Page, path: string) => send(page, 'DELETE', path)

export async function testKey(page: Page): Promise<{ id: string; secret: string }> {
  await paceAdminRequest()
  const teamsResponse = await page.request.get('/api/teams')
  expect(teamsResponse.status()).toBe(200)
  const teams = await teamsResponse.json()
  const response = await mutate(page, '/api/keys', {
    teamId: teams[0].id, name: `Browser ${crypto.randomUUID()}`,
    allowedModels: [], allowedResidencies: [], piiPolicy: 'RerouteToOnPrem',
  })
  expect(response.status()).toBe(201)
  const created = await response.json()
  return { id: created.key.id, secret: created.secret }
}

/** A fresh department and team through the API, so a test can change them without touching the demo data. */
export async function testTeam(page: Page): Promise<{ departmentId: string; teamId: string; departmentName: string; teamName: string }> {
  const suffix = crypto.randomUUID().slice(0, 8)
  const departmentName = `Browser department ${suffix}`
  const teamName = `Browser team ${suffix}`
  const department = await mutate(page, '/api/departments', { name: departmentName, costCenterCode: `e2e-${suffix}` })
  expect(department.status()).toBe(201)
  const departmentId = (await department.json()).id
  const team = await mutate(page, '/api/teams', { departmentId, name: teamName })
  expect(team.status()).toBe(201)
  return { departmentId, teamId: (await team.json()).id, departmentName, teamName }
}

export async function gatewayCall(page: Page, secret: string, headers: Record<string, string>) {
  const catalogue = await (await page.request.get('/api/catalog')).json()
  return page.request.post(`${catalogue.gatewayBaseUrl}/v1/chat/completions`, {
    headers: { Authorization: `Bearer ${secret}`, ...headers },
    data: { model: 'fors/chat-standard', messages: [{ role: 'user', content: 'Synthetic routing rule check' }], max_tokens: 16 },
  })
}

/** The x-fors-rule header of a request that carries the marker header, or null when no rule applied. */
export async function appliedRule(page: Page, secret: string, marker: string): Promise<string | null> {
  const response = await gatewayCall(page, secret, { 'x-e2e': marker })
  expect(response.status()).toBe(200)
  return response.headers()['x-fors-rule'] ?? null
}

export const themes = ['light', 'dark', 'lumen'] as const
export const themeStorageKey = 'fors-theme'

/** The user card at the bottom of the side menu: the button that opens the user menu (theme, Your access, Sign out). */
export function userMenuButton(page: Page): Locator {
  return page.getByRole('complementary').getByRole('button', { name: /account menu$/ })
}

/** Opens the user menu from the side menu's user card and returns it. */
export async function openUserMenu(page: Page): Promise<Locator> {
  await userMenuButton(page).click()
  const menu = page.getByRole('menu', { name: 'Your account' })
  await expect(menu).toBeVisible()
  return menu
}

/** Every page in src/admin-ui/src/router/index.ts, plus the 404 page. Keep in sync with the router. */
/**
 * Every page of the admin UI's router (src/admin-ui/src/router/index.ts), with the tabs and views that show other
 * content (?tab=), plus the 403 and 404 pages, as Källa's accessibility spec scans them. Setup is public and has
 * its own spec (setup.spec.ts). Keep it in step with the router: src/admin-ui/src/router/a11yPages.spec.ts checks it.
 */
export const pages = ['/', '/usage', '/usage?tab=requests', '/operations', '/operations/stability', '/pii-incidents', '/keys',
  '/organisation', '/integrations', '/data-access', '/catalog', '/routes', '/routing-rules', '/providers', '/providers?tab=models',
  '/budgets', '/audit', '/settings', '/help', '/help/pages/keys', '/forbidden', '/no-such-page']

/**
 * The list-and-detail pages (layout audit Q1 A) and their lists' names: where a page stacks (below 1 024 px), a chosen
 * item is a page of its own (`/routes/<name>`), which the narrow scans open from the list.
 */
export const listDetailPages: [path: string, list: string][] = [['/organisation', 'Departments'], ['/routes', 'Routes'], ['/routing-rules', 'Routing rules']]

/** Opens the first item of a list-and-detail page's list and waits for its detail page. */
export async function openFirstDetail(page: Page, path: string, list: string): Promise<void> {
  await ready(page, path)
  await page.getByRole('navigation', { name: list }).getByRole('button').first().click()
  await expect(page.getByRole('navigation', { name: list })).toHaveCount(0)
  await expect(page.locator('[data-test="breadcrumb"]')).toBeVisible()
  await expect(page.locator('h1#page-title')).toBeVisible()
}

/** Content-Security-Policy violations the browser reports on the console while the test runs, as Källa's spec checks. */
export function watchCsp(page: Page): string[] {
  const violations: string[] = []
  page.on('console', message => {
    if (/Content Security Policy|Content-Security-Policy/i.test(message.text())) violations.push(message.text())
  })
  return violations
}

export async function ready(page: Page, path: string): Promise<void> {
  await page.goto(path)
  await expect(page.locator('#page-title')).toBeVisible()
  await expect(page.locator('main .animate-spin')).toHaveCount(0)
  // A failed load shows an alert with a "Try again" button; other alerts (a rule without an owner) are content.
  await expect(page.locator('main [role="alert"]').filter({ has: page.getByRole('button', { name: 'Try again' }) })).toHaveCount(0)
  await page.evaluate(() => document.fonts.ready)
}

/** Clicks the row button of a data table row by its visible text. */
export async function openRow(page: Page, text: string): Promise<void> {
  await page.getByRole('row').filter({ hasText: text }).getByRole('button').first().click()
}

/**
 * Targets that fail WCAG 2.2 SC 2.5.8 (Target Size, Minimum, AA). A target passes when it is at least 24 x 24 px, or when a
 * 24 px circle centred on it does not touch any other target (the spacing exception). Checkboxes and radios are skipped:
 * their label is the target; so are visually hidden (`sr-only`) controls, which no pointer can hit.
 */
export async function undersizedControls(page: Page, minimum = 24) {
  return page.evaluate(min => {
    const selector = 'button, a[href], input:not([type="hidden"]), select, textarea, summary, [role="button"], [tabindex]:not([tabindex="-1"])'
    // Visually hidden (`sr-only`: clipped to nothing) is not a pointer target, for example a file input behind a styled
    // button. It stays reachable by keyboard, which this check is not about. Tailwind's `sr-only` is 1 x 1 px with
    // `clip-path: inset(50%)` (older spellings use `clip: rect(0 0 0 0)`), so a control of at most 1 x 1 px counts as
    // hidden too: nothing is designed as a 1 px target.
    const clipped = (style: CSSStyleDeclaration, rect: DOMRect) =>
      /rect\(0(px)?,? 0(px)?,? 0(px)?,? 0(px)?\)/.test(style.clip) || style.clipPath === 'inset(50%)' || (rect.width <= 1 && rect.height <= 1)
    const visible = (element: Element) => {
      const rect = element.getBoundingClientRect()
      const style = getComputedStyle(element)
      return rect.width > 0 && rect.height > 0 && style.visibility !== 'hidden' && !clipped(style, rect) && !element.closest('[aria-hidden="true"], [inert]')
    }
    // A native modal dialog makes the page behind it inert without an inert attribute: only the topmost one counts.
    const root = [...document.querySelectorAll('dialog[open]')].filter(d => d.matches(':modal')).pop() ?? document
    const all = [...root.querySelectorAll(selector)].filter(visible)
    const rects = all.map(element => ({ element, rect: element.getBoundingClientRect() }))
    // The page scrolls under a fixed bar (the phone's tabs), so what the bar covers right now is not beside its controls.
    const fixed = (element: Element | null): Element | null => !element || getComputedStyle(element).position === 'fixed' ? element : fixed(element.parentElement)
    const failures: { id: string; text: string; width: number; height: number }[] = []
    for (const { element, rect } of rects) {
      if (element.matches('input[type="checkbox"], input[type="radio"]') || rect.width >= min && rect.height >= min) continue
      const cx = rect.left + rect.width / 2
      const cy = rect.top + rect.height / 2
      const crowded = rects.some(other => {
        if (other.element === element || other.element.contains(element) || element.contains(other.element) || fixed(other.element) !== fixed(element)) return false
        const dx = Math.max(other.rect.left - cx, 0, cx - other.rect.right)
        const dy = Math.max(other.rect.top - cy, 0, cy - other.rect.bottom)
        return Math.hypot(dx, dy) < min / 2
      })
      if (crowded) failures.push({ id: element.id, text: (element.textContent ?? '').trim().slice(0, 30), width: Math.round(rect.width), height: Math.round(rect.height) })
    }
    return failures
  }, minimum)
}

/**
 * Rows where controls of different heights stand beside each other (docs/admin-ui.md, "The UI kit"). Controls count as
 * beside each other when they share a close ancestor and their middles are on one line. Text areas grow, and are left out.
 */
export async function mixedRows(page: Page): Promise<string[]> {
  return page.evaluate(() => {
    const root = [...document.querySelectorAll('dialog[open]')].filter(d => d.matches(':modal')).pop() ?? document.querySelector('main')!
    const controls = [...root.querySelectorAll<HTMLElement>('.btn, .field-input:not(textarea), [data-control]')]
      .map(element => ({ element, rect: element.getBoundingClientRect() }))
      .filter(c => c.rect.width > 1 && c.rect.height > 1 && getComputedStyle(c.element).visibility !== 'hidden')
    const near = (element: HTMLElement) => { const up: Element[] = []; for (let e = element.parentElement; e && up.length < 4; e = e.parentElement) up.push(e); return up }
    const name = (c: typeof controls[number]) => `${(c.element.getAttribute('aria-label') ?? c.element.id ?? '') || (c.element.textContent ?? '').trim().slice(0, 24)} ${Math.round(c.rect.height * 10) / 10}`
    const rows: string[] = []
    controls.forEach((a, i) => controls.slice(i + 1).forEach(b => {
      const middle = (r: DOMRect) => r.top + r.height / 2
      if (Math.abs(a.rect.height - b.rect.height) <= 0.5 || Math.abs(middle(a.rect) - middle(b.rect)) > 10) return
      if (a.element.contains(b.element) || b.element.contains(a.element)) return
      const other = near(b.element)
      if (near(a.element).some(e => other.includes(e))) rows.push(`${name(a)} | ${name(b)}`)
    }))
    return rows
  })
}

/**
 * Opens a ⋯ menu ("More actions for …") and chooses an item. `within` narrows the search for the menu button (a table
 * row, say); the open menu is teleported to the body, so the item is looked up on the page.
 */
export async function chooseMenuItem(page: Page, item: string | RegExp, within?: Locator): Promise<void> {
  await (within ?? page.getByRole('main')).getByRole('button', { name: /^More actions for / }).first().click()
  await page.getByRole('menuitem', { name: item }).click()
}
