<script setup lang="ts">
import { computed, ref } from 'vue'
import { useMedia } from '@/composables/useMedia'
import type { QueryFilters } from '@/composables/useQueryFilters'
import type { BarFilter } from './filterBox'
import FilterBox from './FilterBox.vue'
import FilterSheet from './FilterSheet.vue'
import PeriodPicker from './PeriodPicker.vue'
import SearchField from './SearchField.vue'

/**
 * The filters above a list or a page's figures (layout rules in docs/admin-ui.md, rule 2), in one order everywhere: the
 * list's search, the period, the filters, and the number of matches. The filters are one box that finds a choice of any of
 * them (FilterBox), on a phone a sheet (FilterSheet). The state is the page's `useQueryFilters`: `q` is the search,
 * `period`, `from` and `to` the period; a filter that is not set is ''.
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
const phone = useMedia('(max-width: 767px)')
const state = computed(() => props.query.filters)
const set = (key: string, value: string) => (state.value[key] = value)
const clear = () => props.query.clear(root.value)
defineExpose({ clear })
</script>

<template>
  <!-- The count is a live region, so it stays in the page while it is empty. -->
  <form ref="root" class="flex flex-wrap items-start gap-2" role="search" :aria-label="label" data-test="filters" @submit.prevent>
    <SearchField
      v-if="search" :id="search.id" :label="search.label" :placeholder="search.placeholder" :model-value="state.q ?? ''" class="min-w-0 flex-1 md:min-w-[240px] md:max-w-sm"
      @update:model-value="set('q', $event)"
    />
    <PeriodPicker v-if="period" :period="state.period ?? ''" :from="state.from" :to="state.to" :id-prefix="period.idPrefix" :presets="period.presets" @change="Object.assign(state, $event)" />
    <template v-if="filters?.length">
      <FilterSheet v-if="phone" :filters="filters" :values="state" :clearable="query.active.value.length > 0" :count="count ?? ''" :compact="search !== undefined" @set="set" @clear="query.clear()" />
      <FilterBox v-else class="flex-1 basis-80" :filters="filters" :values="state" :clearable="query.active.value.length > 0" @set="set" @clear="clear" />
    </template>
    <p v-if="count !== undefined" class="flex min-h-ctl items-center text-small text-fg-2 empty:sr-only max-md:min-h-0 max-md:basis-full" aria-live="polite" data-test="filter-count">{{ count }}</p>
  </form>
</template>
