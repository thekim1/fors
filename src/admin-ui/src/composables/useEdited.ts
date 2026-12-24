import { shallowRef } from 'vue'
import { ApiError } from '@/api/client'

/** Reads a store's list again and finds the item in it. */
export function fromStore<T extends { id: string }>(store: { load: () => Promise<unknown>; items: T[]; error: unknown }) {
  return async (id: string): Promise<T | undefined> => {
    await store.load()
    if (store.error) throw store.error
    return store.items.find((i) => i.id === id)
  }
}

/**
 * The item a form edits, as the form was filled with it. While the form is open the list behind it may be read again, and
 * somebody else may change the item: `edited` stays what the user sees, so its `version` is the one to send with a save
 * (docs/admin-api.md, *Simultaneous changes*). When the save is refused because of such a change, `loadNew` reads the item again
 * and fills the form with it.
 *
 * `show` fills the form (null: a new item), clears its errors and takes what it shows as saved.
 */
export function useEdited<T extends { id: string; version: number }>(read: (id: string) => Promise<T | undefined>, show: (item: T | null) => void) {
  const edited = shallowRef<T | null>(null)

  function start(item: T | null | undefined): void {
    edited.value = item ?? null
    show(edited.value)
  }

  async function loadNew(): Promise<void> {
    if (!edited.value) return
    const now = await read(edited.value.id)
    if (!now) throw new ApiError(404, 'GET', null)
    start(now)
  }

  return { edited, start, loadNew }
}
