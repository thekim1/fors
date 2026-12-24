import { expect, test } from '@playwright/test'
import { login, ready, replace, testTeam } from '../helpers'

test.afterEach(async ({ page }) => { await page.close() })

test('a form that someone else changed meanwhile says so, keeps what was typed and loads the new values', async ({ page }) => {
  await login(page)
  const { departmentId, departmentName } = await testTeam(page)
  await ready(page, `/organisation/${departmentId}`)
  await page.getByRole('button', { name: 'Edit', exact: true }).click()
  const drawer = page.locator('dialog[open]')
  const name = drawer.getByRole('textbox', { name: 'Name', exact: true })
  await expect(name).toHaveValue(departmentName)

  // Someone else saves a change to it: another request, with the version that the form also has.
  const departments: { id: string; costCenterCode: string; version: number }[] = await (await page.request.get('/api/departments')).json()
  const { costCenterCode, version } = departments.find(d => d.id === departmentId)!
  const theirs = await replace(page, `/api/departments/${departmentId}`, { name: `${departmentName} theirs`, costCenterCode, isActive: true, memberGroups: [], version })
  expect(theirs.status()).toBe(200)

  await name.fill(`${departmentName} mine`)
  await drawer.getByRole('button', { name: 'Save changes' }).click()
  const notice = drawer.getByRole('alert')
  await expect(notice).toContainText('after you opened it. Nothing was saved.')
  await expect(name).toHaveValue(`${departmentName} mine`)

  await notice.getByRole('button', { name: 'Load the new values' }).click()
  await expect(name).toHaveValue(`${departmentName} theirs`)
  await expect(name).toBeFocused()
  await expect(notice).toHaveCount(0)

  await name.fill(`${departmentName} mine`)
  await drawer.getByRole('button', { name: 'Save changes' }).click()
  await expect(drawer).toHaveCount(0)
  await expect(page.getByRole('heading', { name: `${departmentName} mine` })).toBeVisible()
})
