<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue'
import { useMedia } from '@/composables/useMedia'
import type { QueryFilters } from '@/composables/useQueryFilters'
import { COMMON, FILTERS } from '@/utils/labels'
import FilterChip, { type ChipOption } from './FilterChip.vue'
import FilterTextChip from './FilterTextChip.vue'
import MenuButton from './MenuButton.vue'
import PeriodPicker from './PeriodPicker.vue'
import SearchField from './SearchField.vue'
import UiButton from './UiButton.vue'
import UiDialog from './UiDialog.vue'

export interface BarFilter {
  /** Its key in the page's `useQueryFilters`, and so in the address. */
  key: string
  label: string
  /** What the chip says when nothing is chosen, e.g. "All teams". */
  any: string
  /** The choices. Left out, the filter is free text. */
  options?: ChipOption[]
  hint?: string
  /** Not one of the page's main filters: under *Add filter* until it is chosen or the address sets it. */
  more?: boolean
}

/**
 * The filters above a list or a page's figures (layout rules in docs/admin-ui.md, rule 2), in one order everywhere:
 * search, period, the main filters, *Add filter* with the others, *Clear filters*, and the number of matches. The state is
 * the page's `useQueryFilters`: `q` is the search, `period`, `from` and `to` the period.
 *
 * On a phone the search or period stays, and the other filters are in a sheet behind *Filters (n)*, where n says how many
 * are set; one or two filters that fit are shown as they are.
 */
const props = defineProps<{
  /** What is filtered, for screen readers: "Filter keys". */
  label: string
  query: QueryFilters
  filters?: BarFilter[]
  search?: { id: string; label: string; placeholder?: string }
  period?: { idPrefix: string; presets?: readonly string[] }
  /** E.g. "3 of 12 keys"; '' while it is being counted, or when nothing is left out. */
  count?: string
}>()

const root = ref<HTMLElement | null>(null)
const sheet = ref<HTMLElement | null>(null)
const state = computed(() => props.query.filters)
const set = (key: string, value: string) => (state.value[key] = value)
const all = computed(() => props.filters ?? [])
const isSet = (f: BarFilter) => state.value[f.key] !== props.query.defaults[f.key]

// A filter of *Add filter* stays once it was chosen or set, so it does not vanish while its value is changed; its × puts it back.
const added = ref<string[]>([])
watch(() => all.value.filter((f) => f.more && isSet(f)).map((f) => f.key), (keys) => {
  added.value = [...new Set([...added.value, ...keys])]
}, { immediate: true })
const shown = computed(() => all.value.filter((f) => !f.more || added.value.includes(f.key)))
const rest = computed(() => all.value.filter((f) => f.more && !added.value.includes(f.key)))

const phone = useMedia('(max-width: 767px)')
const inSheet = computed(() => phone.value && all.value.length > (props.search || props.period ? 1 : 2))
const sheetOpen = ref(false)
const setInSheet = computed(() => all.value.filter(isSet).length)
const chips = computed(() => (phone.value ? all.value : shown.value))

const control = (within: HTMLElement | null, key: string) => within?.querySelector<HTMLElement>(`[data-filter="${key}"] :is(select, input)`)

function add(key: string): void {
  added.value = [...added.value, key]
  void nextTick(() => {
    const chip = control(root.value, key)
    chip?.focus()
    // Opens the list at once where the browser allows it: choosing the filter was the click.
    try {
      if (chip instanceof HTMLSelectElement) chip.showPicker?.()
    } catch {
      /* The chip has focus; its list opens as any other. */
    }
  })
}
/** The × of a filter from *Add filter* takes the chip away too, so focus goes to *Add filter* (WCAG 2.4.3). */
function removed(filter: BarFilter): void {
  if (!filter.more || phone.value) return
  added.value = added.value.filter((k) => k !== filter.key)
  void nextTick(() => root.value?.querySelector<HTMLElement>('[data-test=add-filter] button')?.focus())
}
function clear(): void {
  added.value = []
  props.query.clear(sheetOpen.value ? sheet.value : root.value)
}
defineExpose({ clear })
</script>

<template>
  <!-- The count is a live region, so it stays in the page while it is empty. -->
  <form ref="root" class="flex flex-wrap items-center gap-2" role="search" :aria-label="label" data-test="filters" @submit.prevent>
    <SearchField
      v-if="search" :id="search.id" :label="search.label" :placeholder="search.placeholder" :model-value="state.q ?? ''"
      class="min-w-[240px] max-w-sm flex-1 max-md:max-w-none" :class="inSheet ? 'max-md:min-w-0' : 'max-md:basis-full'" @update:model-value="set('q', $event)"
    />
    <PeriodPicker
      v-if="period" :period="state.period ?? ''" :from="state.from" :to="state.to" :id-prefix="period.idPrefix" :presets="period.presets" :default-period="query.defaults.period"
      @update:period="set('period', $event)" @update:from="set('from', $event)" @update:to="set('to', $event)"
    />
    <template v-if="!inSheet">
      <template v-for="f in chips" :key="f.key">
        <FilterChip
          v-if="f.options" :data-filter="f.key" :label="f.label" :model-value="state[f.key] ?? ''" :options="f.options" :any="f.any"
          @update:model-value="set(f.key, $event)" @remove="removed(f)"
        />
        <FilterTextChip
          v-else :data-filter="f.key" :label="f.label" :model-value="state[f.key] ?? ''" :any="f.any" :hint="f.hint"
          @update:model-value="set(f.key, $event)" @remove="removed(f)"
        />
      </template>
      <MenuButton
        v-if="rest.length && !phone" :label="FILTERS.add" :items="rest.map((f) => ({ key: f.key, label: f.label }))" align="start"
        button-class="btn h-ctl px-3 text-small text-fg-2 hover:bg-hover hover:text-fg" data-test="add-filter" @select="add"
      >
        + {{ FILTERS.add }}
      </MenuButton>
      <UiButton v-if="query.active.value.length" variant="quiet" data-test="clear-filters" @click="clear">{{ FILTERS.clear }}</UiButton>
    </template>
    <UiButton v-else aria-haspopup="dialog" data-test="filters-open" @click="sheetOpen = true">{{ FILTERS.open(setInSheet) }}</UiButton>
    <p v-if="count !== undefined" class="ml-auto text-small text-fg-2 empty:sr-only max-md:basis-full" aria-live="polite" data-test="filter-count">{{ count }}</p>
    <UiDialog v-if="inSheet" :open="sheetOpen" :title="FILTERS.title" @update:open="sheetOpen = $event">
      <div ref="sheet" class="flex flex-col items-start gap-3" data-test="filter-sheet">
        <template v-for="f in chips" :key="f.key">
          <FilterChip
            v-if="f.options" :data-filter="f.key" :label="f.label" :model-value="state[f.key] ?? ''" :options="f.options" :any="f.any"
            @update:model-value="set(f.key, $event)"
          />
          <FilterTextChip
            v-else :data-filter="f.key" :label="f.label" :model-value="state[f.key] ?? ''" :any="f.any" :hint="f.hint"
            @update:model-value="set(f.key, $event)"
          />
        </template>
      </div>
      <template #actions>
        <UiButton :disabled="!query.active.value.length" data-test="clear-filters" @click="clear">{{ FILTERS.clear }}</UiButton>
        <UiButton variant="primary" data-test="filters-close" @click="sheetOpen = false">{{ count || COMMON.close }}</UiButton>
      </template>
    </UiDialog>
  </form>
</template>
