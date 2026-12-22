import { describe, expect, it } from 'vitest'
import kit from '../../../ui-kit.json'

// The kit's boundary (docs/admin-ui.md, "The UI kit"): its files are copied to Källa as they are, so they may only use
// each other and what ui-kit.json says every application has; and the rest of the app leaves sizes and controls to it.
const sources = import.meta.glob<string>('/src/**/*.{vue,ts}', { query: '?raw', import: 'default', eager: true })
const files = Object.keys(sources)
// An application that copies the kit has a lock: the kit's files there are the lock's, beside the application's own in the
// same folders, and the adapted ones may use what is theirs.
const lock = Object.values(import.meta.glob<{ files: Record<string, string>; adapted: Record<string, string> }>('/ui-kit.lock.json', { import: 'default', eager: true }))[0]
const inKit = (f: string) => (f.endsWith('/*') ? (path: string) => path.startsWith(`/${f.slice(0, -1)}`) : (path: string) => path === `/${f}`)
const listed = (path: string) => (lock ? path.slice(1) in lock.files : kit.files.some((f) => inKit(f)(path)))
const adapted = (path: string) => path.slice(1) in (lock?.adapted ?? {})

function resolve(from: string, spec: string): string {
  if (spec.startsWith('@/')) return `/src/${spec.slice(2)}`
  const parts = from.split('/').slice(0, -1)
  for (const step of spec.split('/')) {
    if (step === '..') parts.pop()
    else if (step !== '.') parts.push(step)
  }
  return parts.join('/')
}

describe('the UI kit', () => {
  it('lists files that exist', () => {
    const missing = kit.files.filter((f) => f.endsWith('.ts') || f.endsWith('.vue')).filter((f) => !files.includes(`/${f}`))
    expect(missing).toEqual([])
    expect(files.filter(listed).length).toBeGreaterThan(40)
  })

  it('imports nothing of the application it is in', () => {
    const outside: string[] = []
    for (const path of files.filter((f) => listed(f) && !adapted(f))) {
      for (const [, spec] of sources[path]!.matchAll(/(?:from\s+|import\(\s*|vi\.mock\(\s*|import\s+)['"]([^'"]+)['"]/g)) {
        if (!spec) continue
        const local = spec.startsWith('.') || spec.startsWith('@/')
        const target = local ? resolve(path, spec) : spec
        const ok = local
          ? kit.provided.includes(spec) || target === '/ui-kit.json' || [target, `${target}.ts`].some((t) => listed(t) && files.includes(t))
          : kit.packages.includes(spec)
        if (!ok) outside.push(`${path} imports ${spec}`)
      }
    }
    expect(outside).toEqual([])
  })

  // The shell (components/layout) has its own search box and menus, larger on purpose.
  it('is the only place that decides how high a control is', () => {
    const own: string[] = []
    for (const path of files.filter((f) => f.endsWith('.vue') && !listed(f) && !f.includes('/components/layout/'))) {
      for (const [tag] of sources[path]!.matchAll(/<(?:UiButton|MenuButton|FilterChip|FilterSelect|FilterTextChip|SegmentedControl|TextField|SelectField|input|select)\b(?:[^>"]|"[^"]*")*>/g)) {
        if (/[\s"'](?:max-md:|md:|sm:)?!?(?:min-|max-)?(?:h|size)-(?!auto|full)[\w[\]().%-]+/.test(/\bclass="([^"]*)"/.exec(tag)?.[0] ?? '')) own.push(`${path}: ${tag.replace(/\s+/g, ' ').slice(0, 120)}`)
      }
    }
    expect(own).toEqual([])
  })

  it('is the only place that draws filters: a page gives FilterBar its list', () => {
    const own = files.filter((f) => f.endsWith('.vue') && !listed(f) && !f.includes('/components/layout/'))
      .filter((f) => /<(?:FilterChip|FilterTextChip|PeriodPicker)\b|role="search"[^>]*aria-label="Filter|aria-label="Search|placeholder="Search/.test(sources[f]!.replace(/<SearchField\b[^>]*>/g, '')))
    expect(own).toEqual([])
    expect(files.filter((f) => sources[f]!.includes('<FilterBar')).length).toBeGreaterThan(0)
  })
})
