import type { RouteLocationNormalizedLoaded, RouteLocationRaw } from 'vue-router'
import type { HandbookFile } from '@/api/types'
import { settingsSection } from '@/components/settings/settingsPage'

/** Help's addresses: a page's is its path in the handbook without `.md`, `/help/pages/keys` or `/help/operations/runbook#alerting`. */
export const HELP_ROUTE = 'help'

/** The router's pages that have no help page (ROUTES_WITHOUT_PAGE in scripts/handbook/generate.py). */
export const ROUTES_WITHOUT_HELP: readonly string[] = ['forbidden', 'not-found', 'setup', HELP_ROUTE]

/** The pages with tabs, the one that opens first at the front: each tab has a help page. */
export const HELP_TABS: Record<string, readonly string[]> = { usage: ['dashboard', 'requests'], providers: ['providers', 'models'] }

/** Where Help is: a page ('' for the contents) and a section of it. */
export interface HelpPlace {
  path: string
  anchor?: string
  /** Labels of the field someone asks about, the nearest first: a section with such a heading comes before `anchor`. */
  labels?: string[]
  /** Someone went there, so the focus goes there too. */
  focus?: boolean
}

/** The handbook page about a page of the console, its tab or its Settings section; null for one without. */
export function helpPagePath(route: Pick<RouteLocationNormalizedLoaded, 'name' | 'query' | 'params'>): string | null {
  const name = typeof route.name === 'string' ? route.name : ''
  if (!name || ROUTES_WITHOUT_HELP.includes(name)) return null
  const tabs = HELP_TABS[name]
  if (tabs) return `pages/${name}-${tabs.find((t) => t === route.query.tab) ?? tabs[0]}.md`
  if (name === 'settings') return `pages/settings-${settingsSection(route.params.section as string | undefined).id}.md`
  return `pages/${name}.md`
}

/** The Help address of a page of the handbook, at a section when `anchor` names one. */
export function helpLocation(path: string, anchor?: string | null): RouteLocationRaw {
  return { name: HELP_ROUTE, params: { page: path.replace(/\.md$/, '').split('/') }, hash: anchor ? `#${anchor}` : undefined }
}

/** The handbook page a Help address names (`page` is the route's repeatable parameter), or '' for the contents. */
export function pagePathOf(page: string | string[] | undefined): string {
  const id = Array.isArray(page) ? page.join('/') : (page ?? '')
  return id ? `${id}.md` : ''
}

/** A page's text without its front matter. */
export function stripFrontMatter(text: string): string {
  return text.replace(/^---\r?\n[\s\S]*?\r?\n---(\r?\n|$)/, '')
}

/** The handbook file a relative address in `file` names; the handbook's links are written to the repository's paths. */
function listedTarget(target: string, file: HandbookFile, files: readonly HandbookFile[]): HandbookFile | null {
  const parts = file.source.split('/').slice(0, -1)
  for (const part of target.split('/')) {
    if (part !== '..') parts.push(...(part === '.' ? [] : [part]))
    else if (parts.pop() === undefined) return null
  }
  return files.find((f) => f.source === parts.join('/')) ?? null
}

/** Where a link in a handbook page leads: another page or section of Help, a page of the console, a web page, or nowhere. */
export type HelpTarget = { t: 'help'; to: RouteLocationRaw } | { t: 'console'; path: string } | { t: 'web'; href: string } | null

export function helpTarget(href: string, file: HandbookFile, files: readonly HandbookFile[]): HelpTarget {
  if (/^https?:\/\/[^/\\]/i.test(href)) return { t: 'web', href }
  if (href.startsWith('/')) return /^\/[/\\]/.test(href) ? null : { t: 'console', path: href }
  const [target = '', anchor] = href.split('#', 2)
  const page = target ? listedTarget(target, file, files) : anchor ? file : null
  return page?.title ? { t: 'help', to: helpLocation(page.path, anchor) } : null
}

/** The address of an image in a page: only one the handbook has. */
export function helpImage(src: string, file: HandbookFile, files: readonly HandbookFile[]): string | null {
  const image = listedTarget(src, file, files)
  return image && !image.title ? `/api/handbook/files/${image.path.split('/').map(encodeURIComponent).join('/')}` : null
}

/** The groups of Help's contents, in their order: a page's first folder. */
export const HELP_GROUPS = ['pages', 'tasks', 'concepts', 'troubleshooting', 'reference', 'operations'] as const
export type HelpGroup = (typeof HELP_GROUPS)[number]

/** The handbook's pages by group, each group by title. */
export function helpContents(files: readonly HandbookFile[]): { group: HelpGroup; files: HandbookFile[] }[] {
  return HELP_GROUPS.map((group) => ({
    group,
    files: files.filter((f) => f.title && f.path.startsWith(`${group}/`)).sort((a, b) => a.title!.localeCompare(b.title!, 'en')),
  })).filter((g) => g.files.length)
}
