import { spawnSync } from 'node:child_process'
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join, resolve } from 'node:path'
import process from 'node:process'
import { afterEach, beforeEach, describe, expect, it } from 'vitest'

const script = resolve('scripts/ui-kit-sync.mjs')
let root, fors, app

const put = (base, path, text) => {
  mkdirSync(dirname(join(base, path)), { recursive: true })
  writeFileSync(join(base, path), text)
}
const read = (path) => readFileSync(join(app, path), 'utf8')
const kit = (files) => put(fors, 'src/admin-ui/ui-kit.json', JSON.stringify({ version: '1.0.0', files }))
const run = (...args) => {
  const { status, stdout, stderr } = spawnSync(process.execPath, [script, ...args], { cwd: app, encoding: 'utf8' })
  return { status, text: stdout + stderr }
}

beforeEach(() => {
  root = mkdtempSync(join(tmpdir(), 'ui-kit-'))
  fors = join(root, 'fors')
  app = join(root, 'app')
  mkdirSync(app)
  kit(['theme.css', 'ui/*'])
  put(fors, 'src/admin-ui/theme.css', 'a\nb\n')
  put(fors, 'src/admin-ui/ui/Button.vue', 'button 1')
  put(fors, 'src/admin-ui/ui/Old.vue', 'old')
})
afterEach(() => rmSync(root, { recursive: true, force: true }))

describe('ui-kit-sync', () => {
  it('copies the listed files, then follows Fors: changed, added and removed; a second run changes nothing', () => {
    expect(run('update', fors)).toMatchObject({ status: 0 })
    expect([read('theme.css'), read('ui/Button.vue')]).toEqual(['a\nb\n', 'button 1'])
    expect(run('check')).toMatchObject({ status: 0 })

    put(fors, 'src/admin-ui/ui/Button.vue', 'button 2')
    put(fors, 'src/admin-ui/ui/New.vue', 'new')
    rmSync(join(fors, 'src/admin-ui/ui/Old.vue'))
    put(app, 'ui/Own.vue', 'the application’s own')
    const { text } = run('update', fors)
    expect(text).toMatch(/updated ui\/Button\.vue\n.*added {3}ui\/New\.vue\nremoved ui\/Old\.vue/s)
    expect([read('ui/Button.vue'), read('ui/New.vue'), read('ui/Own.vue'), existsSync(join(app, 'ui/Old.vue'))]).toEqual(['button 2', 'new', 'the application’s own', false])

    const lock = read('ui-kit.lock.json')
    expect(run('update', fors).text).toBe('UI kit 1.0.0: 4 files.\n')
    expect(read('ui-kit.lock.json')).toBe(lock)
  })

  it('fails the check on an edited or missing copy, and an update then changes nothing', () => {
    run('update', fors)
    put(app, 'theme.css', 'a\r\nb\r\n') // a checkout with Windows line endings is not an edit
    expect(run('check').status).toBe(0)

    put(app, 'ui/Button.vue', 'my button')
    put(fors, 'src/admin-ui/theme.css', 'new theme')
    expect(run('check')).toMatchObject({ status: 1, text: expect.stringContaining('ui/Button.vue') })
    expect(run('update', fors)).toMatchObject({ status: 1, text: expect.stringContaining('Nothing was changed') })
    expect([read('ui/Button.vue'), read('theme.css')]).toEqual(['my button', 'a\r\nb\r\n'])

    put(app, 'ui/Button.vue', 'button 1')
    rmSync(join(app, 'ui/Old.vue'))
    expect(run('check')).toMatchObject({ status: 1, text: expect.stringContaining('ui/Old.vue') })
    expect(run('update', fors).status).toBe(0) // a missing copy comes back
    expect(read('ui/Old.vue')).toBe('old')
  })

  it('never overwrites an adapted file, and says once when Fors changed it', () => {
    run('update', fors)
    const lock = JSON.parse(read('ui-kit.lock.json'))
    put(app, 'ui-kit.lock.json', JSON.stringify({ ...lock, adapted: { 'ui/Button.vue': 'It has our help menu.' } }))
    put(app, 'ui/Button.vue', 'my button')
    expect(run('check').status).toBe(0)
    put(fors, 'src/admin-ui/ui/Button.vue', 'button 2')
    expect(run('update', fors).text).toMatch(/adapted here.*ui\/Button\.vue/s)
    expect(read('ui/Button.vue')).toBe('my button')
    expect(run('update', fors).text).not.toContain('adapted here')
    expect(JSON.parse(read('ui-kit.lock.json')).adapted).toEqual({ 'ui/Button.vue': 'It has our help menu.' })
  })

  it('replaces files that were there before the first update only when told to', () => {
    put(app, 'ui/Button.vue', 'an older copy')
    expect(run('update', fors)).toMatchObject({ status: 1, text: expect.stringContaining('--adopt') })
    expect([read('ui/Button.vue'), existsSync(join(app, 'theme.css'))]).toEqual(['an older copy', false])
    expect(run('update', fors, '--adopt').status).toBe(0)
    expect(read('ui/Button.vue')).toBe('button 1')
  })

  it('says what is wrong when it is called wrongly', () => {
    expect(run()).toMatchObject({ status: 1, text: expect.stringContaining('Usage') })
    expect(run('check')).toMatchObject({ status: 1, text: expect.stringContaining('ui-kit.lock.json') })
    expect(run('update', app)).toMatchObject({ status: 1, text: expect.stringContaining('ui-kit.json') })
  })
})
