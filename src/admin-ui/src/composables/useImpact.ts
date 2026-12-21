import { ref } from 'vue'
import type { Impact } from '@/api/types'

/** Loads what a change affects. `load` never rejects: a failure is in `error`, so a dialog can say so and still go on. */
export function useImpact(fetch: () => Promise<Impact>) {
  const impact = ref<Impact | null>(null)
  const error = ref<unknown>(null)
  const loading = ref(false)
  let latest = 0

  async function load(): Promise<Impact | null> {
    const mine = ++latest
    impact.value = null
    error.value = null
    loading.value = true
    try {
      const result = await fetch()
      if (mine === latest) impact.value = result
      return result
    } catch (e) {
      if (mine === latest) error.value = e
      return null
    } finally {
      if (mine === latest) loading.value = false
    }
  }

  return { impact, error, loading, load }
}
