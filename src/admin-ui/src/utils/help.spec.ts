/// <reference types="node" />
import { readdirSync, readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { describe, expect, it } from 'vitest'
import type { HandbookFile } from '@/api/types'
import { SETTINGS_SECTIONS } from '@/components/settings/settingsPage'
import { inlineText, parseDocument, type DocumentBlock, type Inline } from '@/components/ui/markdown'
import { routes } from '@/router'
import { HELP_TABS, helpContents, helpImage, helpPagePath, helpTarget, pagePathOf, ROUTES_WITHOUT_HELP, stripFrontMatter } from './help'

const file = (path: string, title: string | null = path): HandbookFile => ({ path, source: path.startsWith('operations/') ? path.replace('operations/', 'docs/') : `handbook/${path}`, title, also: [], sha256: '' })
const at = (name: string, query = {}, params = {}) => helpPagePath({ name, query, params })
// Vitest runs in src/admin-ui, two levels below the repository.
const repository = resolve(process.cwd(), '../..')

describe('the help page of a page', () => {
  it('follows the tab and the Settings section, the first one by default', () => {
    expect(at('keys', { key: 'x' })).toBe('pages/keys.md')
    expect(at('usage')).toBe('pages/usage-dashboard.md')
    expect(at('usage', { tab: 'requests' })).toBe('pages/usage-requests.md')
    expect(at('providers', { tab: 'nothing' })).toBe('pages/providers-providers.md')
    expect(at('settings')).toBe('pages/settings-trusted-proxies.md')
    expect(at('settings', {}, { section: 'retention' })).toBe('pages/settings-retention.md')
    for (const name of ROUTES_WITHOUT_HELP) expect(at(name)).toBeNull()
  })

  it('has the name the handbook gives its file', () => {
    const paths = routes.filter((r) => r.name && !r.redirect).flatMap(({ name }) => {
      if (name === 'settings') return SETTINGS_SECTIONS.map((s) => at('settings', {}, { section: s.id }))
      return (HELP_TABS[String(name)] ?? [undefined]).map((tab) => at(String(name), { tab }))
    })
    const written = readdirSync(resolve(repository, 'handbook/pages'))
    expect(written).toContain('keys.md')
    expect(written.filter((f) => !paths.includes(`pages/${f}`))).toEqual([])
  })
})

describe('addresses in a handbook page', () => {
  const keys = file('pages/keys.md')
  const files = [keys, file('reference/roles.md'), file('operations/runbook.md'), file('operations/images/a b.png', null)]

  it('lead to Help, the console or the web, and else nowhere', () => {
    const help = (page: string, hash?: string) => ({ t: 'help', to: { name: 'help', params: { page: page.split('/') }, hash } })
    expect(helpTarget('../reference/roles.md#what-is-a-role', keys, files)).toEqual(help('reference/roles', '#what-is-a-role'))
    expect(helpTarget('../../docs/runbook.md', keys, files)).toEqual(help('operations/runbook'))
    expect(helpTarget('#limits', keys, files)).toEqual(help('pages/keys', '#limits'))
    expect(helpTarget('/usage?tab=requests', keys, files)).toEqual({ t: 'console', path: '/usage?tab=requests' })
    expect(helpTarget('https://example.org', keys, files)).toEqual({ t: 'web', href: 'https://example.org' })
    for (const nowhere of ['javascript:alert(1)', '//evil.example', '/\\evil.example', 'mailto:a@b.se', '../../docs/adr.md', '../../../../etc/passwd', '#', 'data:text/html,x', '../../docs/images/a b.png']) {
      expect(helpTarget(nowhere, keys, files), nowhere).toBeNull()
    }
  })

  it('show only the images the handbook has', () => {
    expect(helpImage('images/a b.png', files[2]!, files)).toBe('/api/handbook/files/operations/images/a%20b.png')
    for (const other of ['https://example.org/p.png', 'images/other.png', 'runbook.md']) expect(helpImage(other, files[2]!, files)).toBeNull()
  })
})

describe('the handbook in Help', () => {
  it('is listed by group and title, without images', () => {
    const files = [file('reference/roles.md', 'Roles'), file('pages/usage.md', 'Usage'), file('pages/keys.md', 'Keys'), file('operations/images/x.png', null), file('other/x.md', 'X')]
    expect(helpContents(files).map((g) => [g.group, ...g.files.map((f) => f.title)])).toEqual([['pages', 'Keys', 'Usage'], ['reference', 'Roles']])
  })

  it('reads the address of a page, and a page without its front matter', () => {
    expect(pagePathOf(['pages', 'keys'])).toBe('pages/keys.md')
    expect(pagePathOf('')).toBe('')
    expect(stripFrontMatter('---\ntitle: X\n---\n# X')).toBe('# X')
    expect(stripFrontMatter('# X\n\n---\n\ny\n---')).toBe('# X\n\n---\n\ny\n---')
  })

  it('has every section that Help in a drawer opens at', () => {
    const source = resolve(repository, 'src/admin-ui/src')
    const drawers = readdirSync(source, { recursive: true, encoding: 'utf8' }).filter((f) => f.endsWith('.vue'))
      .map((f) => ({ f, tag: /<FormHelp [^>]*>/.exec(readFileSync(resolve(source, f), 'utf8'))?.[0] })).filter((d) => d.tag)
    expect(drawers.length).toBeGreaterThan(0)
    for (const { f, tag } of drawers) {
      const page = parseDocument(readFileSync(resolve(repository, 'handbook', / path="([^"]+)"/.exec(tag!)![1]!), 'utf8'))
      const ids = page.flatMap((b) => (b.t === 'heading' ? [b.id] : []))
      const anchors = / :?anchor="([^"]+)"/.exec(tag!)![1]!
      expect(ids, f).toEqual(expect.arrayContaining(anchors.includes("'") ? [...anchors.matchAll(/'([^']+)'/g)].map((m) => m[1]) : [anchors]))
    }
  })

  it('has no page with Markdown that Help would show as raw marks', () => {
    const folders = ['handbook/pages', 'handbook/reference', 'docs']
    const pages = folders.flatMap((f) => readdirSync(resolve(repository, f)).filter((n) => n.endsWith('.md')).map((n) => `${f}/${n}`))
    expect(pages.length).toBeGreaterThan(40)
    const raw = pages.flatMap((p) => texts(parseDocument(stripFrontMatter(readFileSync(resolve(repository, p), 'utf8'))))
      .filter((t) => /\]\(|\*\*|```|(^|\s)#{2,}\s|<\/?(a|b|br|details|div|i|img|kbd|p|sub|summary|sup|table)\b/.test(t)).map((t) => `${p}: ${t.slice(0, 120)}`))
    expect(raw).toEqual([])
  })
})

/** Every text of a page that is not code. */
function texts(blocks: DocumentBlock[]): string[] {
  const plain = (nodes: Inline[]) => inlineText(nodes.filter((n) => n.t !== 'code'))
  return blocks.flatMap((b) => {
    switch (b.t) {
      case 'paragraph': case 'heading': return [plain(b.c)]
      case 'list': return b.items.flatMap((i) => [plain(i.content), ...texts(i.children)])
      case 'table': return [b.head, ...b.rows].flat().map(plain)
      case 'quote': return texts(b.blocks)
      default: return []
    }
  })
}
