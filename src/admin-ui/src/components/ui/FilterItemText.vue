<script setup lang="ts">
import { FILTERS } from '@/utils/labels'
import AppIcon from './AppIcon.vue'
import { headingOf, marked, valueText, type FilterItem } from './filterBox'

/** What one line of the filter box's list or the phone's sheet says: a filter and its value, a choice, or "Show all". */
defineProps<{ item: FilterItem; text: string; value: string; phone?: boolean }>()
</script>

<template>
  <template v-if="item.kind === 'filter'">
    <span class="shrink-0">{{ item.filter.label }}</span>
    <span class="ml-auto min-w-0 truncate" :class="value ? 'font-semibold text-accent-ink' : 'text-fg-3'">{{ value ? valueText(item.filter, value) : item.filter.any }}</span>
    <AppIcon name="chevron_right" :size="18" class="shrink-0 text-fg-3" />
  </template>
  <span v-else-if="item.kind === 'more'" class="font-medium text-accent-ink">{{ FILTERS.showAll(item.count, headingOf(item.filter), text.trim()) }}</span>
  <span v-else-if="item.kind === 'text'" class="min-w-0 truncate">{{ FILTERS.contains(item.filter.label, item.text) }}</span>
  <template v-else>
    <span class="flex min-w-0 flex-1" :class="phone ? 'flex-col' : 'items-center gap-3'">
      <span class="min-w-0 truncate"><span v-for="(p, n) in marked(item.option.label, text)" :key="n" :class="p.hit ? 'font-semibold text-accent-ink' : ''">{{ p.text }}</span></span>
      <span v-if="item.option.hint" class="min-w-0 truncate text-fg-3" :class="phone ? 'text-small' : 'ml-auto text-caption'">{{ item.option.hint }}</span>
    </span>
    <template v-if="item.option.value === value"><AppIcon name="check" :size="18" class="shrink-0 text-accent-ink" /><span class="sr-only">{{ FILTERS.chosen }}</span></template>
  </template>
</template>
