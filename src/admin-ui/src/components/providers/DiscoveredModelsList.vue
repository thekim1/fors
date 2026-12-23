<script setup lang="ts">
import { computed } from 'vue'
import type { DiscoveredModel } from '@/api/types'
import { KIND_LABEL, MODEL_FEATURES, featureLabel } from '@/utils/labels'
import FilterSelect from '../ui/FilterSelect.vue'
import SearchField from '../ui/SearchField.vue'
import UiButton from '../ui/UiButton.vue'
import DiscoveredModelRow from './DiscoveredModelRow.vue'
import { ALL, filterModels, type ModelFilters } from './discoveredModels'
import type { DiscoveredModels } from './useDiscoveredModels'

/** The models in *Discover models*, with the fields that find and sort them. */
const props = defineProps<{ list: DiscoveredModels; updating: boolean }>()
const emit = defineEmits<{ (e: 'update', models: DiscoveredModel[]): void }>()
const filters = defineModel<ModelFilters>('filters', { required: true })
const set = (change: { [K in keyof ModelFilters]?: string }): void => {
  filters.value = { ...filters.value, ...change } as ModelFilters
}

const kindOptions = [{ value: ALL, label: 'All kinds' }, ...Object.entries(KIND_LABEL).map(([value, label]) => ({ value, label }))]
const stateOptions = [
  { value: ALL, label: 'All' },
  { value: 'new', label: 'Not added' },
  { value: 'added', label: 'Already added' },
]
const sortOptions = [
  { value: 'name', label: 'Name' },
  { value: 'context', label: 'Largest context' },
  { value: 'priceAsc', label: 'Lowest price' },
  { value: 'priceDesc', label: 'Highest price' },
]
const featureOptions = computed(() => {
  const present = new Set((props.list.found ?? []).flatMap((m) => m.features))
  const known = MODEL_FEATURES.filter((f) => present.has(f))
  const other = [...present].filter((f) => !(MODEL_FEATURES as readonly string[]).includes(f)).sort()
  return [{ value: ALL, label: 'Any capability' }, ...[...known, ...other].map((f) => ({ value: f, label: featureLabel(f) }))]
})

const visible = computed(() => filterModels(props.list.found ?? [], filters.value, props.list))
const selectable = computed(() => visible.value.filter((m) => !m.alreadyAdded))
const updatable = computed(() => visible.value.filter((m) => props.list.pending(m)))
</script>

<template>
  <div v-if="updatable.length" class="flex flex-wrap items-center justify-between gap-3 rounded-input bg-accent-soft px-4 py-3 text-small">
    <span>The provider reports new capabilities for {{ updatable.length }} {{ updatable.length === 1 ? 'model' : 'models' }} you have added. Your own tags are kept.</span>
    <UiButton size="sm" :loading="updating" @click="emit('update', updatable)">Update {{ updatable.length }} shown</UiButton>
  </div>
  <!-- Stays in view while the list scrolls, where there is room for both. -->
  <div class="flex flex-col gap-3 bg-overlay pb-3 [backdrop-filter:var(--blur)] [@media(min-width:760px)_and_(min-height:600px)]:sticky [@media(min-width:760px)_and_(min-height:600px)]:-top-1 [@media(min-width:760px)_and_(min-height:600px)]:z-10" data-test="discover-filters">
    <div class="flex flex-wrap items-center gap-3">
      <SearchField id="discover-search" :model-value="filters.search" label="Search models" placeholder="Search by name or capability" class="min-w-[200px] flex-1" @update:model-value="set({ search: $event })" />
      <FilterSelect :model-value="filters.kind" label="Kind" :options="kindOptions" @update:model-value="set({ kind: $event })" />
      <FilterSelect :model-value="filters.feature" label="Capability" :options="featureOptions" @update:model-value="set({ feature: $event })" />
      <FilterSelect :model-value="filters.state" label="Show" :options="stateOptions" @update:model-value="set({ state: $event })" />
      <FilterSelect :model-value="filters.sort" label="Sort by" :options="sortOptions" @update:model-value="set({ sort: $event })" />
    </div>
    <label class="flex items-center gap-2 text-small">
      <input type="checkbox" :checked="selectable.length > 0 && selectable.every((m) => list.selected.has(m.id))" :disabled="!selectable.length" @change="list.select(selectable, ($event.target as HTMLInputElement).checked)" />
      Select all shown ({{ selectable.length }} of {{ visible.length }} not yet added)
    </label>
  </div>
  <p v-if="visible.length === 0" class="py-4 text-center text-fg-2">No models match your filters.</p>
  <ul v-else class="flex shrink-0 flex-col divide-y divide-border rounded-input border border-border [&_:is(button,input)]:scroll-mt-40">
    <DiscoveredModelRow v-for="m in visible" :key="m.id" :model="m" :list="list" :updating="updating" @update="emit('update', [m])" />
  </ul>
</template>
