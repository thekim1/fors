import { ref, watch, type Ref } from 'vue'
import { useRoute, useRouter, type LocationQueryRaw } from 'vue-router'

/**
 * What a page has open beside its list (a key's or a request's drawer), kept in the address (`?key=<id>`), so it can be linked and
 * comes back after a reload. Setting it replaces the query (no history entry, like the filters), and a change of the address (a
 * link, the search) is followed. `along` is written with every change: what a link needs to show the item's place, such as its tab.
 */
export function useQueryItem(key: string, along: LocationQueryRaw = {}): Ref<string | null> {
  const route = useRoute()
  const router = useRouter()
  const read = (): string | null => {
    const value = route?.query[key]
    return typeof value === 'string' && value ? value : null
  }
  const item = ref(read())
  watch(item, (value) => {
    if (!route || !router?.replace || read() === value) return
    const query: LocationQueryRaw = { ...route.query, ...along, [key]: value ?? undefined }
    if (value === null) delete query[key]
    void router.replace({ query })
  })
  watch(read, (value) => (item.value = value))
  return item
}
