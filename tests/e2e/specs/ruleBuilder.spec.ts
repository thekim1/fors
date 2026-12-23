import { expect, test } from '@playwright/test'
import { login, mutate, ready, remove, testTeam } from '../helpers'

test.afterEach(async ({ page }) => { await page.close() })

// WP9: a rule is built without writing code, tested before it is saved, and the saved rule answers the same.
test('build a rule from rows, test it unsaved, save it, and open it again unchanged', async ({ page }) => {
  await login(page)
  const suffix = crypto.randomUUID().slice(0, 8)
  const name = `Built rule ${suffix}`
  const team = await testTeam(page)
  const stored = async () => (await (await page.request.get(`/api/routing-rules?scopeId=${team.teamId}`)).json()) as { id: string; condition: string }[]
  let ruleId: string | undefined
  try {
    // The rule is the test team's only, so no other test's request can meet it.
    await ready(page, '/routing-rules')
    await page.getByRole('button', { name: 'New rule', exact: true }).click()
    const drawer = page.getByRole('dialog', { name: 'New rule', exact: true })
    await drawer.getByLabel('Title', { exact: true }).fill(name)
    await drawer.getByRole('switch', { name: 'Enabled' }).click()
    await drawer.getByRole('radio', { name: 'Team', exact: true }).click()
    await drawer.getByRole('checkbox', { name: new RegExp(team.teamName) }).check()
    await drawer.getByRole('button', { name: 'Add condition' }).click()
    await drawer.getByLabel('Field').selectOption({ label: 'Prompt size (tokens)' })
    await drawer.locator('#rule-condition-value-0').fill('20000')
    await expect(drawer.getByText('As code: prompt_tokens > 20000')).toBeVisible()
    await drawer.locator('#rule-target-0').fill('fors/chat-onprem')

    await drawer.getByRole('button', { name: 'Test', exact: true }).click()
    const dialog = page.getByRole('dialog', { name: 'Test this rule' })
    await dialog.getByLabel('Model the client asks for').fill('fors/chat-standard')
    await dialog.getByLabel('Team', { exact: true }).selectOption(team.teamId)
    await dialog.getByText('Usage values').click()
    await dialog.getByLabel('Prompt tokens').fill('30000')
    await dialog.getByRole('button', { name: 'Run test' }).click()
    await expect(dialog.getByRole('heading', { name: `${name} applies` })).toBeVisible()
    expect(await stored()).toEqual([])
    await dialog.getByRole('button', { name: 'Close', exact: true }).click()
    await expect(dialog).toBeHidden()

    const created = page.waitForResponse(r => r.url().endsWith('/api/routing-rules') && r.request().method() === 'POST')
    await drawer.getByRole('button', { name: 'Create rule' }).click()
    ruleId = (await (await created).json()).id
    await expect(drawer).toBeHidden()
    expect((await stored()).map(r => r.condition)).toEqual(['prompt_tokens > 20000'])

    // Saved, the same request gets the same answer.
    const saved = await (await mutate(page, '/api/routing-rules/test', { model: 'fors/chat-standard', teamId: team.teamId, promptTokens: 30000 })).json()
    expect(saved.applied.map((a: { ruleId: string }) => a.ruleId)).toContain(ruleId)
  } finally {
    if (ruleId) await remove(page, `/api/routing-rules/${ruleId}`)
  }
})
