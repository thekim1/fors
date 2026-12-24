import { expect, test } from '@playwright/test'
import { confirmDialog, login, ready, replace, testTeam } from '../helpers'

test.afterEach(async ({ page }) => { await page.close() })

test('email notifications: a test that fails says why, mistakes are marked, and the settings are kept', async ({ page }) => {
  await login(page)
  const before = await (await page.request.get('/api/settings/email')).json()
  try {
    await ready(page, '/settings/email')
    const add = page.getByRole('button', { name: 'Add list' })
    const save = page.getByRole('button', { name: 'Save changes' })
    await page.getByLabel('Send email notifications').check()
    await page.getByLabel('Server', { exact: true }).fill('mail.invalid')
    await page.getByLabel('User name').fill('fors')
    await page.getByLabel('Password').fill('synthetic')
    await page.getByLabel('Sender address').fill('fors@example.se')

    // No such server: the test says so, and what is typed stays.
    await page.getByLabel('Send to').fill('operations@example.se')
    await page.getByRole('button', { name: 'Send test email' }).click()
    await expect(page.getByText('The mail server could not be reached.')).toBeVisible({ timeout: 30_000 })

    await add.click()
    const list = page.locator('[data-test=email-list]').last()
    await expect(list.getByLabel('Name', { exact: true })).toBeFocused()
    await list.getByLabel('Name', { exact: true }).fill('Browser operations')
    await list.getByLabel('Email addresses').fill('operations@example.se\nnobody')
    await save.click()
    await expect(list.getByLabel('Email addresses')).toBeFocused()
    await expect(list.getByText('“nobody” is not an email address.')).toBeVisible()
    await list.getByLabel('Email addresses').fill('operations@example.se')
    await list.getByLabel('Keys', { exact: false }).check()
    await save.click()
    await expect(page.locator('[data-test=save-bar-count]')).toBeHidden()

    await ready(page, '/settings/email')
    await expect(page.getByRole('button', { name: 'Remove Browser operations' })).toBeVisible()
    await expect(page.getByLabel('Password')).toHaveValue('')
    await expect(page.getByText('One is stored.')).toBeVisible()

    // The stored password does not follow to another server.
    await page.getByLabel('Server', { exact: true }).fill('other.invalid')
    await save.click()
    await expect(page.getByLabel('Password')).toBeFocused()
    await page.getByRole('button', { name: 'Discard' }).click()
    await confirmDialog(page, /discard/i, /discard/i)
    await expect(page.getByLabel('Server', { exact: true })).toHaveValue('mail.invalid')
  } finally {
    const { host, port, security, fromAddress, consoleUrl, recipients } = before
    await replace(page, '/api/settings/email', { enabled: false, host, port, security, userName: null, password: null, fromAddress, consoleUrl, recipients })
  }
})

test('a department turns its own email notifications on and off, and keeps the addresses', async ({ page }) => {
  await login(page)
  const { departmentId } = await testTeam(page)
  const section = page.locator('[data-test=department-email]')
  const change = async (address: string | null) => {
    await section.getByRole('button', { name: 'Change email notifications' }).click()
    const drawer = page.getByRole('dialog', { name: 'Email notifications' })
    await drawer.getByRole('switch', { name: 'Send email notifications' }).click()
    if (address !== null) await drawer.getByLabel('Email addresses').fill(address)
    await drawer.getByRole('button', { name: 'Save changes' }).click()
    return drawer
  }
  await ready(page, `/organisation/${departmentId}`)
  await expect(section.getByText('Off', { exact: true })).toBeVisible()
  const drawer = await change('nobody')
  await expect(drawer.getByText('“nobody” is not an email address.')).toBeVisible()
  await drawer.getByLabel('Email addresses').fill('department@example.se')
  await drawer.getByRole('button', { name: 'Save changes' }).click()
  await expect(drawer).toBeHidden()
  await expect(section.getByText('On', { exact: true })).toBeVisible()
  await ready(page, `/organisation/${departmentId}`)
  await expect(section.getByText('department@example.se')).toBeVisible()
  await change(null)
  await expect(section.getByText('Off', { exact: true })).toBeVisible()
  await expect(section.getByText('department@example.se')).toBeVisible()
})
