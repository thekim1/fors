<script setup lang="ts">
import { computed, nextTick, ref } from 'vue'
import { COMMON, FILTERS } from '@/utils/labels'
import AppIcon from './AppIcon.vue'
import { filterGroups, headingOf, MOST_SHOWN, valueText, type BarFilter, type FilterItem } from './filterBox'
import FilterItemText from './FilterItemText.vue'
import ModalDialog from './ModalDialog.vue'
import { NO_PASSWORD_MANAGER } from './noAutofill'
import UiButton from './UiButton.vue'

/**
 * The filter bar's filters on a phone (layout rules in docs/admin-ui.md, rule 2): a button that opens them in a sheet, and
 * the ones that are set in a row under it, which scrolls sideways. The sheet has one line for each filter with its value;
 * a line opens the filter's choices in the same sheet, and the search on top finds a choice of any filter.
 */
const props = defineProps<{
  filters: BarFilter[]
  values: Record<string, string>
  clearable: boolean
  /** What the filters leave, e.g. "3 of 12 keys": the button that closes the sheet says it. */
  count: string
  /** Beside a search field: only as wide as its text. */
  compact: boolean
}>()
const emit = defineEmits<{ (e: 'set', key: string, value: string): void; (e: 'clear'): void }>()

const button = ref<HTMLButtonElement | null>(null)
const heading = ref<HTMLElement | null>(null)
const open = ref(false)
const text = ref('')
const oneKey = ref('')
const one = computed(() => props.filters.find((f) => f.key === oneKey.value))
const chosen = computed(() => props.filters.filter((f) => props.values[f.key]))
const groups = computed(() => (open.value ? filterGroups(props.filters, text.value, one.value) : []))
const searching = computed(() => text.value.trim() !== '')
const found = computed(() => groups.value.reduce((n, g) => n + g.items.length, 0))
const empty = computed(() => (one.value && !one.value.options ? FILTERS.type : FILTERS.none(text.value.trim())))
const label = computed(() => (one.value ? (one.value.options ? FILTERS.search(headingOf(one.value)) : one.value.label) : FILTERS.searchAll))

/** The pressed line goes away with the list it was in, so focus goes to the new list's heading, which says where one is. */
function show(key: string, words = ''): void {
  text.value = words
  oneKey.value = key
  open.value = true
  void nextTick(() => heading.value?.focus())
}
function close(): void {
  open.value = false
  text.value = ''
  oneKey.value = ''
}
function pick(item: FilterItem): void {
  if (item.kind === 'filter') return show(item.filter.key)
  if (item.kind === 'more') return show(item.filter.key, text.value)
  emit('set', item.filter.key, item.kind === 'text' ? item.text : item.option.value)
  show('')
}
function clear(): void {
  emit('clear')
  void nextTick(() => (open.value ? heading.value : button.value)?.focus())
}
function remove(key: string): void {
  emit('set', key, '')
  void nextTick(() => button.value?.focus())
}
</script>

<template>
  <button
    ref="button" type="button" class="btn h-ctl min-w-0 bg-surface px-4 text-small shadow-inset-input" :class="compact ? 'shrink-0' : 'flex-1 justify-start font-normal text-fg-2'"
    aria-haspopup="dialog" data-control data-test="filters-open" @click="show('')"
  >
    <span class="truncate">{{ compact ? FILTERS.title : FILTERS.by(filters.map((f) => f.label)) }}</span>
  </button>
  <!-- The last one is cut at the edge, which shows that there are more. -->
  <ul
    v-if="chosen.length" class="-mx-4 my-0 flex w-[calc(100%+32px)] list-none items-center gap-2 overflow-x-auto px-4 py-0 [scrollbar-width:none]" :aria-label="FILTERS.inUse" data-test="filters-in-use"
  >
    <li v-for="f in chosen" :key="f.key" class="inline-flex h-ctl shrink-0 items-center rounded-full bg-accent-soft text-small text-accent-ink" :data-filter="f.key" :data-test="`chip-${f.label}`" data-control>
      <button type="button" class="h-full max-w-64 truncate rounded-full pl-4" :aria-label="FILTERS.change(f.label, valueText(f, values[f.key]!))" data-test="chip-edit" @click="show(f.key)">
        {{ f.label }}: <span class="font-semibold">{{ valueText(f, values[f.key]!) }}</span>
      </button>
      <button type="button" class="grid size-11 shrink-0 place-items-center rounded-full" :aria-label="FILTERS.remove(f.label)" data-test="chip-remove" @click="remove(f.key)"><span aria-hidden="true">×</span></button>
    </li>
    <li class="shrink-0"><UiButton variant="quiet" data-test="clear-filters" @click="clear">{{ FILTERS.clear }}</UiButton></li>
  </ul>
  <ModalDialog
    v-slot="{ titleId }" :open="open" class="material-overlay !inset-x-0 !bottom-0 !top-auto m-0 flex h-[calc(100dvh-40px)] w-full max-w-none flex-col overflow-hidden rounded-t-sheet text-fg"
    @update:open="close"
  >
    <header class="flex items-center gap-1 px-3 pt-4">
      <button v-if="one" type="button" class="grid size-11 shrink-0 place-items-center rounded-full hover:bg-hover" :aria-label="FILTERS.all" data-test="filters-back" @click="show('')"><AppIcon name="chevron_right" class="rotate-180" :size="24" /></button>
      <h2 :id="titleId" ref="heading" tabindex="-1" data-autofocus class="flex-1 text-title-3 outline-none" :class="one ? '' : 'pl-3'">{{ one ? one.label : FILTERS.title }}</h2>
      <button type="button" class="grid size-11 shrink-0 place-items-center rounded-full hover:bg-hover" :aria-label="COMMON.close" @click="close"><AppIcon name="close" :size="22" /></button>
    </header>
    <div class="relative mx-6 mt-2">
      <AppIcon name="search" class="pointer-events-none absolute left-3 top-1/2 -translate-y-1/2 text-fg-3" />
      <input
        v-model="text" type="search" autocomplete="off" v-bind="NO_PASSWORD_MANAGER" class="field-input !pl-10" :aria-label="label" :placeholder="one && !one.options ? (one.hint ?? one.any) : label"
        data-test="filter-search"
      />
    </div>
    <div class="min-h-0 flex-1 overflow-y-auto overscroll-contain px-3 pb-4 pt-2" data-test="filter-sheet">
      <section v-for="g in groups" :key="g.key">
        <h3 v-if="g.filter && g.items.length" class="px-3 pb-1 pt-3 text-caption text-fg-3">{{ g.filter.options ? FILTERS.found(headingOf(g.filter), g.found, g.of) : g.filter.label }}</h3>
        <ul class="m-0 list-none p-0">
          <li v-for="item in g.items" :key="item.key" class="border-b border-border last:border-0">
            <button
              type="button" class="flex min-h-12 w-full items-center gap-3 rounded-control px-3 py-1.5 text-left" :data-option="item.key"
              :aria-pressed="item.kind === 'value' ? item.option.value === (values[item.filter.key] ?? '') : undefined" @click="pick(item)"
            >
              <FilterItemText phone :item="item" :text="text" :value="values[item.filter.key] ?? ''" />
            </button>
          </li>
        </ul>
        <p v-if="one && g.found > MOST_SHOWN" class="px-3 py-2 text-caption text-fg-3">{{ FILTERS.tooMany(MOST_SHOWN) }}</p>
      </section>
      <p v-if="!found" class="px-3 py-8 text-center text-fg-2">{{ empty }}</p>
    </div>
    <p class="sr-only" role="status">{{ !searching ? '' : found ? FILTERS.choices(found) : empty }}</p>
    <footer class="flex gap-2 border-t border-border px-6 pb-[max(16px,env(safe-area-inset-bottom))] pt-3">
      <UiButton :disabled="!clearable" data-test="clear-filters" @click="clear">{{ FILTERS.clear }}</UiButton>
      <UiButton variant="primary" class="min-w-0 flex-1" data-test="filters-close" @click="close">{{ FILTERS.show(count) }}</UiButton>
    </footer>
  </ModalDialog>
</template>
