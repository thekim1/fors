/** The filter bar's lists, without the page: what is offered for a text, and what a set filter says (FilterBox, FilterSheet). */

export interface FilterOption {
  value: string
  label: string
  /** What tells two with the same label apart (a key's team and department); it is searched too. */
  hint?: string
}

export interface BarFilter {
  /** Its key in the page's `useQueryFilters`, and so in the address. */
  key: string
  label: string
  /** The heading of its choices, e.g. "Departments"; the label when it has no better one ("Status"). */
  plural?: string
  /** The choice that means "not filtered", e.g. "All teams". */
  any: string
  /** The choices. Left out, the filter is free text. */
  options?: FilterOption[]
  /** What free text is compared with, e.g. "A name or e-mail". */
  hint?: string
}

export type FilterItem =
  | { kind: 'filter'; key: string; filter: BarFilter }
  | { kind: 'value'; key: string; filter: BarFilter; option: FilterOption }
  | { kind: 'text'; key: string; filter: BarFilter; text: string }
  | { kind: 'more'; key: string; filter: BarFilter; count: number }

export interface FilterGroup {
  key: string
  /** The filter the items are values of; none for the list of filters. */
  filter?: BarFilter
  items: FilterItem[]
  /** How many choices match, and how many there are. */
  found: number
  of: number
}

/** A search among all filters shows this many of each, then "Show all". */
const PER_FILTER = 3
/** One filter's own list: more than this is not useful to scroll, and slow to draw. */
export const MOST_SHOWN = 200

export const headingOf = (f: BarFilter): string => f.plural ?? f.label

/** The options with every word of the text, in their own order; those that begin with it come first. */
export function matching(options: readonly FilterOption[], text: string): FilterOption[] {
  const words = text.trim().toLowerCase().split(/\s+/).filter(Boolean)
  const first = words[0]
  if (!first) return [...options]
  const found = options.filter((o) => {
    const within = `${o.label} ${o.hint ?? ''}`.toLowerCase()
    return words.every((w) => within.includes(w))
  })
  const begins = (o: FilterOption) => o.label.toLowerCase().startsWith(first)
  return [...found.filter(begins), ...found.filter((o) => !begins(o))]
}

/** A label in parts, to mark where the text was found. */
export function marked(label: string, text: string): { text: string; hit: boolean }[] {
  const word = text.trim().split(/\s+/)[0]?.toLowerCase() ?? ''
  const at = word ? label.toLowerCase().indexOf(word) : -1
  if (at < 0) return [{ text: label, hit: false }]
  return [
    { text: label.slice(0, at), hit: false },
    { text: label.slice(at, at + word.length), hit: true },
    { text: label.slice(at + word.length), hit: false },
  ].filter((p) => p.text)
}

export const valueItem = (filter: BarFilter, option: FilterOption): FilterItem => ({ kind: 'value', key: `${filter.key}-${option.value}`, filter, option })

/**
 * What the box lists: the filters while nothing is typed; the matches of every filter for a text; or, with `one`, that
 * filter's own choices, its "All …" first.
 */
export function filterGroups(filters: readonly BarFilter[], text: string, one?: BarFilter): FilterGroup[] {
  const typed = text.trim()
  if (one) {
    if (!one.options) return [{ key: one.key, filter: one, items: typed ? [{ kind: 'text', key: `${one.key}-text`, filter: one, text: typed }] : [], found: 0, of: 0 }]
    const found = matching(one.options, typed)
    const shown = found.slice(0, MOST_SHOWN).map((o) => valueItem(one, o))
    return [{ key: one.key, filter: one, items: typed ? shown : [valueItem(one, { value: '', label: one.any }), ...shown], found: found.length, of: one.options.length }]
  }
  if (!typed) return [{ key: 'filters', items: filters.map((filter) => ({ kind: 'filter', key: `filter-${filter.key}`, filter })), found: 0, of: 0 }]
  return filters.map((filter): FilterGroup => {
    if (!filter.options) return { key: filter.key, filter, items: [{ kind: 'text', key: `${filter.key}-text`, filter, text: typed }], found: 1, of: 1 }
    const found = matching(filter.options, typed)
    const items = found.slice(0, PER_FILTER).map((o) => valueItem(filter, o))
    if (found.length > PER_FILTER) items.push({ kind: 'more', key: `more-${filter.key}`, filter, count: found.length })
    return { key: filter.key, filter, items, found: found.length, of: filter.options.length }
  }).filter((g) => g.items.length > 0)
}

/** What a set filter says. A value the options do not have (they are being read, or it is gone) shows as "…". */
export const valueText = (filter: BarFilter, value: string): string =>
  filter.options ? (filter.options.find((o) => o.value === value)?.label ?? '…') : value
