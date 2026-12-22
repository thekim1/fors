import { ref, type Ref } from 'vue'

/** Loads something that is asked for again and again: only the latest answer counts. `load` never rejects: a failure is in `error`. */
export function useLatest<T, A extends unknown[] = []>(fetch: (...args: A) => Promise<T>) {
  const data = ref(null) as Ref<T | null>
  const error = ref<unknown>(null)
  const loading = ref(false)
  let latest = 0

  /** Forgets what is shown, also an answer still on its way. */
  function clear(): void {
    latest += 1
    data.value = null
    error.value = null
    loading.value = false
  }

  async function load(...args: A): Promise<T | null> {
    clear()
    const mine = latest
    loading.value = true
    try {
      const result = await fetch(...args)
      if (mine === latest) data.value = result
      return result
    } catch (e) {
      if (mine === latest) error.value = e
      return null
    } finally {
      if (mine === latest) loading.value = false
    }
  }

  return { data, error, loading, load, clear }
}
