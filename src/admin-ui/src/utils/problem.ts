import { isApiError } from '@/api/client'
import type { ChangedProblem, InUseProblem, ScopedRulesProblem, SharedNameProblem } from '@/api/types'
import { formatDateTime } from './format'

export function problemMessage(error: unknown): string {
  if (!isApiError(error)) return 'Something went wrong. Try again.'
  if (error.status === 0) return "Can't reach the server. Check your connection and try again."
  const server = error.problem?.detail || error.problem?.title
  if (server) return server
  switch (error.status) {
    case 401:
      return 'Your session has expired. Sign in again.'
    case 403:
      return "You don't have permission to do that."
    case 404:
      return "That item doesn't exist any more. Refresh the page."
    case 409:
      return 'That conflicts with something that already exists.'
    case 429:
      return 'Too many requests. Wait a moment and try again.'
    default:
      return error.status >= 500 ? 'The server had a problem. Try again in a moment.' : 'The request was rejected. Check your input.'
  }
}

/** Every message by field, for a form without those fields; else what went wrong. */
export function allProblems(error: unknown): string {
  const fields = isApiError(error) ? Object.values(error.fieldErrors).flat() : []
  return fields.length ? fields.join(' ') : problemMessage(error)
}

/** Maps ProblemDetails `errors` (any casing) onto form field names. First message per field. */
export function mapFieldErrors(error: unknown, fields: readonly string[]): Record<string, string> {
  const result: Record<string, string> = {}
  if (!isApiError(error)) return result
  for (const [key, messages] of Object.entries(error.fieldErrors)) {
    // `Targets[0].weight` and `targets[1]` both belong to the `targets` field.
    const match = fields.find((f) => f.toLowerCase() === key.toLowerCase().replace(/^\$\./, '').replace(/\[\d+\].*$/, ''))
    const message = messages[0]
    if (match && message) result[match] = message
  }
  return result
}

/** Seconds to wait after a 429: the response's Retry-After header, else a `retryAfter` problem extension, if any. */
export function retryAfterSeconds(error: unknown): number | null {
  if (!isApiError(error) || error.status !== 429) return null
  if (error.retryAfter !== null) return error.retryAfter
  const value = error.problem?.retryAfter
  return typeof value === 'number' ? value : null
}

/**
 * The 409 returned when deleting a team or department that still has routing rules: the caller must ask the user whether
 * to delete the rules or deactivate them, then repeat the delete with that choice. Null for any other error.
 */
export function scopedRulesProblem(error: unknown): ScopedRulesProblem | null {
  if (!isApiError(error) || error.status !== 409) return null
  const problem = error.problem
  if (problem?.code !== 'routing_rules_scoped' || !Array.isArray(problem.rules)) return null
  return problem as ScopedRulesProblem
}

/** The 409 returned when a model gets a name another provider has: ask the user, then repeat with `confirmSharedName`. Null for any other error. */
export function sharedNameProblem(error: unknown): SharedNameProblem | null {
  return isApiError(error) && error.status === 409 && error.problem?.code === 'model_name_shared' ? (error.problem as SharedNameProblem) : null
}

/** The 409 returned while routes or routing rules use what is being changed: they are listed, to link to. Null for any other error. */
export function inUseProblem(error: unknown): InUseProblem | null {
  return isApiError(error) && error.status === 409 && error.problem?.code === 'in_use' ? (error.problem as InUseProblem) : null
}

/** The 409 returned when what a form shows was changed after it was opened (FormError offers to load the new values). Null for any other error. */
export function changedProblem(error: unknown): ChangedProblem | null {
  return isApiError(error) && error.status === 409 && error.problem?.code === 'changed_meanwhile' ? (error.problem as ChangedProblem) : null
}

export function changedMessage({ changedBy, changedAt }: ChangedProblem): string {
  const who = changedBy ? `${changedBy} changed this${changedAt ? ` ${formatDateTime(changedAt)}` : ''}` : 'Someone changed this'
  return `${who}, after you opened it. Nothing was saved.`
}
