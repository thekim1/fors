import { ref, type Ref } from 'vue'

/**
 * Small helper for thin resource stores: tracks loading/error around an API call. Only the latest call counts: when a
 * filter changes before an earlier, slower answer arrives, that answer does not replace the newer one.
 */
export function useLoadable<T>(initial: T) {
  const data = ref(initial) as Ref<T>
  const loading = ref(false)
  const error = ref<unknown>(null)
  const loaded = ref(false)
  let latest = 0

  async function run(fetcher: () => Promise<T>): Promise<T | null> {
    const call = ++latest
    loading.value = true
    error.value = null
    try {
      const result = await fetcher()
      if (call === latest) {
        data.value = result
        loaded.value = true
      }
      return result
    } catch (e) {
      if (call === latest) error.value = e
      return null
    } finally {
      if (call === latest) loading.value = false
    }
  }

  return { data, loading, error, loaded, run }
}

export function replaceById<T extends { id: string }>(list: T[], item: T): T[] {
  const index = list.findIndex((x) => x.id === item.id)
  return index === -1 ? [...list, item] : list.map((x) => (x.id === item.id ? item : x))
}

export function removeById<T extends { id: string }>(list: T[], id: string): T[] {
  return list.filter((x) => x.id !== id)
}
