import { nextTick, reactive, ref } from 'vue'
import type { ChangedProblem, InUseProblem } from '@/api/types'
import { changedMessage, changedProblem, inUseProblem, mapFieldErrors, problemMessage } from '@/utils/problem'

/**
 * Submit-time validation for forms. `fields` maps a field name to the DOM id of its control so the
 * first invalid field can receive focus. Server ProblemDetails errors are mapped by field name.
 */
export function useFormErrors<K extends string>(fieldIds: Record<K, string>) {
  const errors = reactive({}) as Partial<Record<K, string>>
  const formError = ref<string | null>(null)
  /** Set with formError when routes or rules stand in the way, to link to them (InUseLinks). */
  const inUse = ref<InUseProblem | null>(null)
  /** Set with formError when somebody else changed the item meanwhile (FormError offers to load the new values). */
  const changed = ref<ChangedProblem | null>(null)

  function clear(): void {
    for (const key of Object.keys(errors)) delete errors[key as K]
    formError.value = null
    inUse.value = null
    changed.value = null
  }

  function focusFirstInvalid(): void {
    void nextTick(() => {
      const first = (Object.keys(fieldIds) as K[]).find((k) => errors[k])
      if (first) document.getElementById(fieldIds[first])?.focus()
    })
  }

  /** Returns true when no client-side errors were set. */
  function validate(checks: Partial<Record<K, string | null | false | undefined>>): boolean {
    clear()
    for (const [key, message] of Object.entries(checks) as [K, string | null | false | undefined][]) {
      if (message) errors[key] = message
    }
    const ok = Object.keys(errors).length === 0
    if (!ok) focusFirstInvalid()
    return ok
  }

  function applyServerError(error: unknown): void {
    clear()
    const mapped = mapFieldErrors(error, Object.keys(fieldIds))
    for (const [key, message] of Object.entries(mapped)) errors[key as K] = message
    if (Object.keys(mapped).length > 0) focusFirstInvalid()
    else {
      changed.value = changedProblem(error)
      formError.value = changed.value ? changedMessage(changed.value) : problemMessage(error)
      inUse.value = inUseProblem(error)
    }
  }

  return { errors, formError, inUse, changed, clear, validate, applyServerError }
}
