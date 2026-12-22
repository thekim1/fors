import { describe, expect, it } from 'vitest'
import { useLoadable } from './loadable'

function later<T>() {
  let resolve!: (value: T) => void
  let reject!: (error: unknown) => void
  const promise = new Promise<T>((ok, fail) => { resolve = ok; reject = fail })
  return { promise, resolve, reject }
}

describe('useLoadable', () => {
  it('keeps the latest answer when an earlier one arrives after it, or fails', async () => {
    const list = useLoadable<string>('')
    const [slow, failing, fast] = [later<string>(), later<string>(), later<string>()]
    const runs = [list.run(() => slow.promise), list.run(() => failing.promise), list.run(() => fast.promise)]
    fast.resolve('new')
    await runs[2]
    expect([list.data.value, list.loading.value]).toEqual(['new', false])
    slow.resolve('old')
    failing.reject(new Error('late'))
    expect(await runs[0]).toBe('old') // its caller still gets what it asked for
    await runs[1]
    expect([list.data.value, list.error.value, list.loading.value]).toEqual(['new', null, false])
  })
})
