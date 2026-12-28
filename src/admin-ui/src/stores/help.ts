import { defineStore } from 'pinia'
import { ref } from 'vue'
import { api } from '@/api'
import type { HandbookIndex } from '@/api/types'
import type { HelpPlace } from '@/utils/help'
import { useLoadable } from './loadable'

/** The handbook's list of pages, and the Help panel: whether it is open, where it is, and the way back. */
export const useHelpStore = defineStore('help', () => {
  const index = useLoadable<HandbookIndex | null>(null)
  const loadIndex = () => index.run(() => api.handbook.index())

  const open = ref(false)
  const place = ref<HelpPlace>({ path: '' })
  const trail = ref<HelpPlace[]>([])

  function openAt(path: string): void {
    trail.value = []
    place.value = { path, focus: true }
    open.value = true
  }

  function move(next: HelpPlace): void {
    if (next.path !== place.value.path) trail.value.push(place.value)
    place.value = next
  }

  /** A link in the panel. */
  const show = (path: string, anchor?: string) => move({ path, anchor, focus: true })

  /** Another page of the console opened, and has the focus: the panel follows without taking it. */
  function follow(path: string): void {
    if (open.value && path !== place.value.path) move({ path })
  }

  function back(): void {
    const last = trail.value.pop()
    if (last) place.value = { ...last, focus: true }
  }

  return { index: index.data, loading: index.loading, error: index.error, loaded: index.loaded, loadIndex, open, place, trail, openAt, show, follow, back }
})
