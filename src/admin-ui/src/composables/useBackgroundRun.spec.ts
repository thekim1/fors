import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { defineComponent } from 'vue'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { useUiStore } from '@/stores/ui'
import { useBackgroundRun } from './useBackgroundRun'

interface State {
  running: boolean
  lastRunAt: string | null
  error: string | null
}

const state = (overrides: Partial<State> = {}): State => ({ running: false, lastRunAt: 'monday', error: null, ...overrides })
const read = vi.fn<() => Promise<State>>()
const start = vi.fn<() => Promise<State>>()

async function mountRun() {
  let run!: ReturnType<typeof useBackgroundRun<State>>
  const wrapper = mount(
    defineComponent({
      setup() {
        run = useBackgroundRun<State>({ read, start, finished: (s) => (s.error ? 'Failed' : 'Done') })
        return () => null
      },
    }),
  )
  await flushPromises()
  return { run, wrapper, notify: vi.spyOn(useUiStore(), 'notify') }
}

const look = (times = 1) => vi.advanceTimersByTimeAsync(3000 * times)

beforeEach(() => {
  vi.useFakeTimers()
  setActivePinia(createPinia())
  read.mockReset().mockResolvedValue(state())
  start.mockReset().mockResolvedValue(state())
})
afterEach(() => vi.useRealTimers())

describe('useBackgroundRun', () => {
  it('reads the state once and does not follow a run nobody started here', async () => {
    const { run } = await mountRun()
    expect(run.status.value).toEqual(state())
    await look(5)
    expect(read).toHaveBeenCalledOnce()
  })

  it('follows a run until it has finished, also one longer than two minutes, and says so once', async () => {
    const { run, notify } = await mountRun()
    await run.runNow()
    expect(run.status.value?.running).toBe(true)

    read.mockResolvedValue(state({ running: true }))
    await look(100)
    expect(notify).not.toHaveBeenCalled()

    read.mockResolvedValue(state({ lastRunAt: 'tuesday' }))
    await look(5)
    expect(notify.mock.calls).toEqual([['Done']])
    expect(run.status.value?.lastRunAt).toBe('tuesday')
  })

  it('says when the run failed', async () => {
    const { run, notify } = await mountRun()
    await run.runNow()
    read.mockResolvedValue(state({ lastRunAt: 'tuesday', error: 'no' }))
    await look()
    expect(notify.mock.calls).toEqual([['Failed']])
  })

  it('keeps looking when one look fails, but gives up on a run that never shows', async () => {
    const { run, notify } = await mountRun()
    await run.runNow()
    read.mockRejectedValueOnce(new Error('offline'))
    await look(100)
    expect(read).toHaveBeenCalledTimes(1 + 40)
    expect(notify).not.toHaveBeenCalled()
  })

  it('stops when the page is left, also while an answer is on its way', async () => {
    const { run, wrapper, notify } = await mountRun()
    await run.runNow()
    let answer!: (s: State) => void
    read.mockReturnValue(new Promise((resolve) => (answer = resolve)))
    await look()
    wrapper.unmount()
    answer(state({ lastRunAt: 'tuesday' }))
    await look(5)
    expect(read).toHaveBeenCalledTimes(2)
    expect(notify).not.toHaveBeenCalled()
  })

  it('shows why a run could not start', async () => {
    const { run } = await mountRun()
    start.mockRejectedValue(new Error('already running'))
    await run.runNow()
    expect(run.runError.value).toBeInstanceOf(Error)
    expect(run.starting.value).toBe(false)
    await look(3)
    expect(read).toHaveBeenCalledOnce()
  })
})
