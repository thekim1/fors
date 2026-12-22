/**
 * Conditions as rows of field, comparison and value, all of which must hold (joined by &&). The rows write the same
 * expression text as an admin would type; the text is what is stored. Text the rows cannot show exactly (||, !, lists,
 * request parameters, single quotes, …) is `null` here and stays in the code view, unchanged.
 */
export interface ConditionRow {
  uid: number
  field: string
  /** The header's name, for the field `headers`. */
  name: string
  op: string
  value: string
}

type Kind = 'text' | 'number' | 'flag'

export const CONDITION_FIELDS: { value: string; label: string; kind: Kind }[] = [
  { value: 'model', label: 'Model asked for', kind: 'text' },
  { value: 'prompt_tokens', label: 'Prompt size (tokens)', kind: 'number' },
  { value: 'pii_detected', label: 'Personal data', kind: 'flag' },
  { value: 'headers', label: 'Header', kind: 'text' },
  { value: 'budget_used', label: 'Budget used (%)', kind: 'number' },
  { value: 'tokens_used', label: 'Token limit used (%)', kind: 'number' },
  { value: 'endpoint', label: 'Endpoint', kind: 'text' },
  { value: 'key_name', label: 'Key name', kind: 'text' },
  { value: 'team_name', label: 'Team name', kind: 'text' },
  { value: 'department_name', label: 'Department name', kind: 'text' },
]

export const CONDITION_OPS: Record<Kind, { value: string; label: string }[]> = {
  text: [
    { value: '==', label: 'is' },
    { value: '!=', label: 'is not' },
    { value: 'startsWith', label: 'starts with' },
    { value: 'endsWith', label: 'ends with' },
    { value: 'contains', label: 'contains' },
  ],
  number: [
    { value: '>', label: 'is over' },
    { value: '>=', label: 'is at least' },
    { value: '<', label: 'is under' },
    { value: '<=', label: 'is at most' },
    { value: '==', label: 'is' },
    { value: '!=', label: 'is not' },
  ],
  flag: [
    { value: 'yes', label: 'was found' },
    { value: 'no', label: 'was not found' },
  ],
}

export const kindOf = (field: string): Kind => CONDITION_FIELDS.find((f) => f.value === field)?.kind ?? 'text'

let nextUid = 1
export const newRow = (field = 'model'): ConditionRow => ({ uid: nextUid++, field, name: '', op: CONDITION_OPS[kindOf(field)][0]!.value, value: '' })

const NUMBER = /^\d+(\.\d+)?$/
const number = (value: string): string => value.trim().replace(',', '.')
const quote = (text: string): string => `"${text.replace(/["\\]/g, '\\$&')}"`

/** Why a row says nothing yet, or null when it is complete. */
export function rowProblem(row: ConditionRow): string | null {
  const kind = kindOf(row.field)
  if (row.field === 'headers' && !row.name.trim()) return 'Enter the name of the header.'
  if (kind === 'number' && !NUMBER.test(number(row.value))) return 'Enter a number, 0 or higher.'
  if (kind === 'text' && row.value === '') return 'Enter what to compare with.'
  return null
}

function rowText(row: ConditionRow): string {
  if (row.field === 'pii_detected') return row.op === 'no' ? '!pii_detected' : 'pii_detected'
  // An unfinished row is written without its missing part. That is not a valid condition, so it cannot be saved: leaving
  // the row out would make the rule match more than the admin sees.
  const incomplete = rowProblem(row) !== null
  const field = row.field === 'headers' ? `headers[${row.name.trim() ? quote(row.name.trim()) : ''}]` : row.field
  const value = incomplete ? '' : kindOf(row.field) === 'number' ? number(row.value) : quote(row.value)
  return /^\w+$/.test(row.op) ? `${field}.${row.op}(${value})` : `${field} ${row.op} ${value}`.trimEnd()
}

export const writeCondition = (rows: ConditionRow[]): string => rows.map(rowText).join(' && ')

const STRING = '"((?:[^"\\\\\\n]|\\\\["\'\\\\])*)"'
const FIELD = `(?:(${CONDITION_FIELDS.filter((f) => f.kind === 'text' && f.value !== 'headers').map((f) => f.value).join('|')})|headers\\s*\\[\\s*${STRING}\\s*\\])`
const TEXT_COMPARE = new RegExp(`^${FIELD}\\s*(==|!=)\\s*${STRING}$`)
const TEXT_CALL = new RegExp(`^${FIELD}\\s*\\.\\s*(startsWith|endsWith|contains)\\s*\\(\\s*${STRING}\\s*\\)$`)
const NUMBER_COMPARE = /^(prompt_tokens|budget_used|tokens_used)\s*(==|!=|>=|<=|>|<)\s*(\d+(?:\.\d+)?)$/
const FLAG = /^(!\s*)?pii_detected$/

const unquote = (text: string): string => text.replace(/\\(.)/g, '$1')

function readRow(text: string): ConditionRow | null {
  const flag = FLAG.exec(text)
  if (flag) return { ...newRow('pii_detected'), op: flag[1] ? 'no' : 'yes' }
  const compared = NUMBER_COMPARE.exec(text)
  if (compared) return { ...newRow(compared[1]), op: compared[2]!, value: compared[3]! }
  const match = TEXT_COMPARE.exec(text) ?? TEXT_CALL.exec(text)
  if (!match) return null
  const row = { ...newRow(match[1] ?? 'headers'), name: unquote(match[2] ?? ''), op: match[3]!, value: unquote(match[4]!) }
  return rowProblem(row) || row.name !== row.name.trim() ? null : row
}

/** The parts between && that are outside quotes. */
function split(text: string): string[] {
  const parts: string[] = []
  let start = 0
  let quoted = false
  for (let i = 0; i < text.length; i++) {
    if (quoted && text[i] === '\\') i++
    else if (text[i] === '"') quoted = !quoted
    else if (!quoted && text.startsWith('&&', i)) {
      parts.push(text.slice(start, i))
      start = i + 2
      i++
    }
  }
  return [...parts, text.slice(start)]
}

/** The condition as rows, or null when only code can show it. An empty condition is no rows. */
export function readCondition(text: string): ConditionRow[] | null {
  if (!text.trim()) return []
  const rows = split(text).map((part) => readRow(part.trim()))
  return rows.every((r) => r !== null) ? rows : null
}
