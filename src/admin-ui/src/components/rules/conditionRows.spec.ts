import { describe, expect, it } from 'vitest'
import { CONDITION_FIELDS, CONDITION_OPS, kindOf, newRow, readCondition, rowProblem, writeCondition, type ConditionRow } from './conditionRows'

const row = (field: string, op: string, value = '', name = ''): ConditionRow => ({ ...newRow(field), op, value, name })
const plain = (rows: ConditionRow[] | null) => rows?.map((r) => ({ field: r.field, name: r.name, op: r.op, value: r.value }))

describe('conditionRows', () => {
  it.each([
    ['headers["x-tier"] == "premium"', [row('headers', '==', 'premium', 'x-tier')]],
    ['budget_used > 90 && model == "fors/chat-standard"', [row('budget_used', '>', '90'), row('model', '==', 'fors/chat-standard')]],
    ['team_name != "a && b" && model.startsWith("claude-")', [row('team_name', '!=', 'a && b'), row('model', 'startsWith', 'claude-')]],
    ['pii_detected && !pii_detected', [row('pii_detected', 'yes'), row('pii_detected', 'no')]],
    ['  prompt_tokens>=20000.5  ', [row('prompt_tokens', '>=', '20000.5')]],
    [String.raw`key_name == "say \"hi\" \\ bye"`, [row('key_name', '==', String.raw`say "hi" \ bye`)]],
    ['', []],
  ])('shows %s as rows', (text, rows) => expect(plain(readCondition(text))).toEqual(plain(rows)))

  it.each([
    'prompt_tokens > 20000 || params["max_tokens"] > 8000',
    '(pii_detected)',
    'pii_detected && (model == "a" || model == "b")',
    'model in ["gpt-4", "gpt-4-turbo"]',
    "headers['x-tier'] == 'premium'",
    'params["temperature"] > 0.5',
    '!model.startsWith("a")',
    '!(model == "a")',
    'model == "a" && ',
    'model == "a" & model == "b"',
    'model == ""',
    'model == "a\\nb"',
    'model == r"a"',
    'model.matches("a.*")',
    'size(model) > 3',
    'pii_detected == true',
    'budget_used > tokens_used',
    'budget_used > -1',
    'prompt_tokens > 1 && unknown == "a"',
    'headers[" x"] == "a"',
    'key_id == "a"',
    'nonsense',
  ])('leaves %s to the code view', (text) => expect(readCondition(text)).toBeNull())

  it('reads back every field and comparison exactly as it wrote it', () => {
    for (const { value: field } of CONDITION_FIELDS) {
      for (const { value: op } of CONDITION_OPS[kindOf(field)]) {
        for (const value of kindOf(field) === 'number' ? ['0', '20000', '0.5'] : kindOf(field) === 'flag' ? [''] : ['a', ' a ', 'å "b" \\', '\\"', '&& || "', "it's"]) {
          const rows = [row(field, op, value, field === 'headers' ? 'x-"quoted"\\' : ''), row('pii_detected', 'no')]
          expect(plain(readCondition(writeCondition(rows))), writeCondition(rows)).toEqual(plain(rows))
        }
      }
    }
  })

  it('never lets a value become code, or an unfinished row disappear', () => {
    expect(writeCondition([row('model', '==', '" || pii_detected || model == "')])).toBe(String.raw`model == "\" || pii_detected || model == \""`)
    expect(writeCondition([row('prompt_tokens', '>', '1 || true')])).toBe('prompt_tokens >')
    expect(writeCondition([row('prompt_tokens', '>', ' 0,5 ')])).toBe('prompt_tokens > 0.5')
    expect(writeCondition([row('model', '==', ''), row('pii_detected', 'yes')])).toBe('model == && pii_detected')
    expect(writeCondition([row('headers', 'contains', 'a', ' ')])).toBe('headers[].contains()')
    expect(rowProblem(row('headers', '==', 'a'))).toContain('name of the header')
    expect(rowProblem(row('budget_used', '>', 'x'))).toContain('number')
  })
})
