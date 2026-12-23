<script setup lang="ts">
import { computed } from 'vue'
import { focusFilters, type QueryFilters } from '@/composables/useQueryFilters'
import { FILTERS } from '@/utils/labels'
import { valueText, type BarFilter } from './filterBox'
import UiButton from './UiButton.vue'

/** In place of figures the filters leave nothing of: names each filter, with a button that takes it away. */
const props = defineProps<{
  /** What there is none of: "requests". */
  what: string
  filters: BarFilter[]
  query: QueryFilters
  /** The page's longest period, offered while a shorter one is chosen. */
  longest?: string
}>()
const chosen = computed(() => props.filters.filter((f) => props.query.filters[f.key]))
/** The button goes away with what it changed, so focus goes to the filters. */
function set(key: string, value: string): void {
  props.query.filters[key] = value // eslint-disable-line vue/no-mutating-props -- the page's state, shared as FilterBar shares it
  focusFilters()
}
function clear(): void {
  props.query.clear()
  focusFilters()
}
</script>

<template>
  <section class="material rounded-card p-7 text-center max-md:p-5" :aria-label="FILTERS.noMatches(what)" data-test="no-matches">
    <h2 class="text-heading">{{ FILTERS.noMatches(what) }}</h2>
    <p class="mx-auto mt-1 max-w-sm text-fg-2">{{ FILTERS.noMatchesHint }}</p>
    <div class="mt-5 flex flex-wrap justify-center gap-2 max-md:flex-col">
      <UiButton v-for="f in chosen" :key="f.key" icon="close" class="max-w-full" @click="set(f.key, '')"><span class="truncate">{{ f.label }}: {{ valueText(f, query.filters[f.key]!) }}</span><span class="sr-only">. {{ FILTERS.remove(f.label) }}</span></UiButton>
    </div>
    <div class="mt-3 flex flex-wrap justify-center gap-2 max-md:flex-col">
      <UiButton v-if="longest && query.filters.period !== longest" variant="quiet" @click="set('period', longest)">{{ FILTERS.showPeriod(FILTERS.periods[longest] ?? longest) }}</UiButton>
      <UiButton variant="quiet" @click="clear">{{ FILTERS.clear }}</UiButton>
    </div>
  </section>
</template>
