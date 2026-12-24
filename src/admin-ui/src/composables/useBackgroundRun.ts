import { onBeforeUnmount, onMounted, ref, type Ref } from 'vue'
import { useUiStore } from '@/stores/ui'

const POLL_MS = 3000
/** Looks at a run that is not seen running (not started yet, or by another instance) before giving up: two minutes. */
const MAX_IDLE_LOOKS = 40

interface RunState {
  running: boolean
  lastRunAt: string | null
}

interface BackgroundRun<T> {
  read: () => Promise<T>
  start: () => Promise<T>
  /** What to say when a run started here has finished. */
  finished: (state: T) => string
  /** Called with every state read, after `status` is set. */
  onRead?: (state: T) => void
}

/**
 * The state of a job that runs in the admin API's background, read when the component is mounted. `runNow` starts a run and follows it
 * until it has finished.
 */
export function useBackgroundRun<T extends RunState>({ read, start, finished, onRead }: BackgroundRun<T>) {
  const ui = useUiStore()
  const status = ref(null) as Ref<T | null>
  const loading = ref(true)
  const loadError = ref<unknown>(null)
  const runError = ref<unknown>(null)
  const starting = ref(false)
  let poll: ReturnType<typeof setTimeout> | undefined
  let unmounted = false

  function show(state: T): void {
    status.value = state
    onRead?.(state)
  }

  async function load(): Promise<void> {
    loading.value = true
    loadError.value = null
    try {
      show(await read())
    } catch (e) {
      loadError.value = e
    } finally {
      loading.value = false
    }
  }

  function follow(since: string | null, looksLeft = MAX_IDLE_LOOKS): void {
    clearTimeout(poll)
    if (looksLeft > 0 && !unmounted) poll = setTimeout(() => void look(since, looksLeft), POLL_MS)
  }

  async function look(since: string | null, looksLeft: number): Promise<void> {
    let running = false
    try {
      const state = await read()
      if (unmounted) return
      show(state)
      running = state.running
      if (!running && state.lastRunAt !== since) {
        ui.notify(finished(state))
        return
      }
    } catch {
      // The next look shows the state.
    }
    follow(since, running ? looksLeft : looksLeft - 1)
  }

  async function runNow(): Promise<void> {
    runError.value = null
    starting.value = true
    const since = status.value?.lastRunAt ?? null
    try {
      show({ ...(await start()), running: true })
      follow(since)
    } catch (e) {
      runError.value = e
    } finally {
      starting.value = false
    }
  }

  onMounted(load)
  onBeforeUnmount(() => {
    unmounted = true
    clearTimeout(poll)
  })

  return { status, loading, loadError, load, runNow, runError, starting }
}
