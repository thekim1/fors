import { computed, ref } from 'vue'
import { api } from '@/api'
import { filterEntries, KEY_ROLES, navGroups, type SearchEntry } from '@/router/nav'
import { useAuthStore } from '@/stores/auth'
import { helpContents, helpLocation, HELP_ROUTE } from '@/utils/help'
import { HELP, KEY_STATUS } from '@/utils/labels'
import type { RouteLocationRaw } from 'vue-router'

/** How many items of one kind the search shows; the rest are counted. */
export const ITEMS_PER_KIND = 6

export interface ItemGroup {
  /** The kind's name in the plural, as on its page: Keys, Models. */
  label: string
  entries: SearchEntry[]
  /** Matches that are not shown. */
  more: number
}

interface Source {
  label: string
  /** The page of the menu that lists the items: who may open it may find them. */
  page: string
  load: () => Promise<SearchEntry[]>
}

/** An item to find: its name, a line that tells it from others with the same name, and where it opens. */
function entry(page: string, group: string, id: string, label: string, to: RouteLocationRaw, details: (string | null | undefined | false)[], words: (string | null | undefined)[] = []): SearchEntry {
  const icon = navGroups.flatMap((g) => g.items).find((i) => i.name === page)?.icon ?? 'search'
  const shown = details.filter((d): d is string => !!d)
  return { id: `${group}:${id}`, label, group, icon, description: shown.join(' · '), to, text: [label, ...shown, ...words].filter(Boolean).join(' ').toLowerCase() }
}

const SOURCES: Source[] = [
  {
    label: 'Keys',
    page: 'keys',
    load: async () =>
      (await api.keys.list()).map((k) =>
        entry('keys', 'Keys', k.id, k.name, { name: 'keys', query: { key: k.id } }, [k.prefix, k.teamName, k.departmentName, k.status !== 'Active' && KEY_STATUS[k.status].label], [k.integrationName])),
  },
  {
    label: 'Teams and departments',
    page: 'organisation',
    load: async () => {
      const [departments, teams] = await Promise.all([api.departments.list(), api.teams.list()])
      const open = (department: string): RouteLocationRaw => ({ name: 'organisation', params: { department } })
      return [
        ...departments.map((d) => entry('organisation', 'Teams and departments', d.id, d.name, open(d.id), ['Department', d.costCenterCode])),
        ...teams.map((t) => entry('organisation', 'Teams and departments', t.id, t.name, open(t.departmentId), ['Team', t.departmentName])),
      ]
    },
  },
  {
    label: 'Providers',
    page: 'providers',
    load: async () =>
      (await api.providers.list()).map((p) =>
        entry('providers', 'Providers', p.id, p.displayName || p.name, { name: 'providers', query: { q: p.name } }, [p.displayName && p.name, !p.isEnabled && 'Disabled'])),
  },
  {
    label: 'Models',
    page: 'providers',
    load: async () =>
      (await api.models.list()).map((m) =>
        entry('providers', 'Models', m.id, m.name, { name: 'providers', query: { tab: 'models', q: m.name } }, [m.providerName, m.upstreamModel !== m.name && m.upstreamModel, !m.isEnabled && 'Disabled'])),
  },
  {
    label: 'Routes',
    page: 'routes',
    load: async () =>
      (await api.routes.list()).map((r) => entry('routes', 'Routes', r.id, r.name, { name: 'routes', params: { route: r.name } }, [r.description, !r.isEnabled && 'Disabled'])),
  },
  {
    label: 'Routing rules',
    page: 'routing-rules',
    load: async () =>
      (await api.routingRules.list()).map((r) =>
        entry('routing-rules', 'Routing rules', r.id, r.name, { name: 'routing-rules', params: { rule: r.id } }, [r.description, !r.isEnabled && 'Off'])),
  },
]

/** Who cannot open the providers and routes finds the models they can call, in the catalogue. */
const CATALOGUE: Source = {
  label: 'Models',
  page: 'catalog',
  load: async () => {
    const catalog = await api.catalog.get()
    return [...catalog.routes, ...catalog.models].map((m) => entry('catalog', 'Models', m.name, m.name, { name: 'catalog', query: { q: m.name } }, [m.description]))
  },
}

/** Help's pages, which every role reads: by title and by the other words the handbook gives them. */
const HELP_PAGES = {
  label: HELP.title,
  load: async (): Promise<SearchEntry[]> => {
    const contents = helpContents((await api.handbook.index()).files)
    const pages = contents.flatMap((g) => g.files.map((f) => ({ id: f.path, label: f.title!, to: helpLocation(f.path), description: HELP.groups[g.group], words: f.also })))
    return [{ id: HELP_ROUTE, label: HELP.title, to: { name: HELP_ROUTE }, description: HELP.description, words: HELP.words }, ...pages].map(({ words, ...e }) => ({
      ...e, id: `${HELP_ROUTE}:${e.id}`, group: HELP.title, icon: 'help', text: [e.label, e.description, ...words].join(' ').toLowerCase(),
    }))
  },
}

/** What the search field says it finds, by role. */
export function useSearchLabel() {
  const auth = useAuthStore()
  return computed(() => (auth.hasAnyRole(KEY_ROLES) ? 'Search pages, keys and models' : 'Search pages and models'))
}

/**
 * The search's items beside pages: keys, teams, models, routes and rules the user may open, and Help's pages. They are read when the user
 * starts to type (`load`), once each time the search opens; the ones from last time are shown meanwhile. A list that cannot be read
 * leaves the others to be found and is named in `failed`.
 */
export function useItemSearch() {
  const auth = useAuthStore()
  const found = ref<Record<string, SearchEntry[]>>({})
  const failed = ref<string[]>([])
  const loading = ref(false)
  let latest = 0

  const pages = navGroups.flatMap((g) => g.items)
  const sources = computed(() => {
    const own = SOURCES.filter((s) => pages.some((p) => p.name === s.page && auth.canOpen(p)))
    return [...own, ...(own.some((s) => s.label === 'Models') ? [] : [CATALOGUE]), HELP_PAGES]
  })

  async function load(): Promise<void> {
    const call = ++latest
    loading.value = true
    const failures: string[] = []
    await Promise.all(sources.value.map(async (source) => {
      try {
        const entries = await source.load()
        if (call === latest) found.value = { ...found.value, [source.label]: entries }
      } catch {
        failures.push(source.label)
      }
    }))
    if (call !== latest) return
    failed.value = failures
    loading.value = false
  }

  /** The items that match, by kind; none without a query. */
  function search(query: string): ItemGroup[] {
    if (!query.trim()) return []
    return sources.value.flatMap(({ label }) => {
      const matches = filterEntries(found.value[label] ?? [], query)
      return matches.length ? [{ label, entries: matches.slice(0, ITEMS_PER_KIND), more: Math.max(0, matches.length - ITEMS_PER_KIND) }] : []
    })
  }

  return { load, search, loading, failed }
}
