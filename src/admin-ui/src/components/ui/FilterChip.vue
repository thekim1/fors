<script setup lang="ts">
import { computed, nextTick, ref, useId } from 'vue'
import { FILTERS } from '@/utils/labels'

export interface ChipOption {
  value: string
  label: string
}

/**
 * One filter of a filter row (layout rules in docs/admin-ui.md, rule 2): a chip whose name says the filter and its value
 * ("Rating: Thumbs down"), a native select inside it, so the keyboard and screen readers get a real list box. A set chip
 * is coloured and has an × of its own ("Remove the rating filter"); unset, it shows the `any` text. The × goes with
 * its own click, so focus moves to the chip's select, not to the body (WCAG 2.4.3). The focus ring goes round the
 * whole chip, not the select inside it, so it doesn't cut through the name. A native select is as wide as its longest
 * option; the chip is as wide as the chosen one, which `data-value` repeats, unseen, to size it. It is capped at 20rem, and
 * a long value ends in "…".
 */
const props = defineProps<{ label: string; modelValue: string; options: ChipOption[]; any: string; unset?: string }>()
const emit = defineEmits<{ (e: 'update:modelValue', value: string): void; (e: 'remove'): void }>()
const id = `chip-${useId()}`
/** The value that means "not filtered" (empty by default). */
const unsetValue = computed(() => props.unset ?? '')
const set = computed(() => props.modelValue !== unsetValue.value)
const known = computed(() => !set.value || props.options.some((o) => o.value === props.modelValue))
/** A value the options do not have (they are being read, or what the address names is gone) shows as "…". */
const shown = computed(() => (set.value ? (props.options.find((o) => o.value === props.modelValue)?.label ?? '…') : props.any))
const select = ref<HTMLSelectElement | null>(null)
function remove(): void {
  emit('update:modelValue', unsetValue.value)
  emit('remove')
  void nextTick(() => select.value?.focus())
}
</script>

<template>
  <span
    class="inline-flex h-ctl min-w-0 max-w-[min(100%,20rem)] items-center rounded-full text-small has-[select:focus-visible]:outline-2 has-[select:focus-visible]:outline-offset-2 has-[select:focus-visible]:outline-(--focus) has-[select:focus-visible]:outline-solid"
    :class="set ? 'bg-accent-soft text-accent-ink shadow-inset-selected' : 'bg-surface text-fg shadow-inset-input'"
    data-control :data-test="`chip-${label}`"
  >
    <label :for="id" class="shrink-0 cursor-pointer pl-3 font-medium">{{ label }}:</label>
    <span
      class="inline-grid h-full min-w-0 grid-cols-[minmax(0,1fr)] after:invisible after:col-start-1 after:row-start-1 after:h-0 after:overflow-hidden after:whitespace-pre after:pl-1 after:content-[attr(data-value)]"
      :class="set ? 'after:pr-2' : 'after:pr-4'" :data-value="shown"
    >
      <select
        :id="id" ref="select" :value="modelValue" class="col-start-1 row-start-1 h-full w-0 min-w-full cursor-pointer appearance-none truncate rounded-full bg-transparent py-0 pl-1 text-small focus-visible:outline-none"
        :class="set ? 'pr-1' : 'pr-3'" data-test="chip-select"
        @change="emit('update:modelValue', ($event.target as HTMLSelectElement).value)"
      >
        <option :value="unsetValue">{{ any }}</option>
        <option v-if="!known" :value="modelValue">{{ shown }}</option>
        <option v-for="o in options" :key="o.value" :value="o.value">{{ o.label }}</option>
      </select>
    </span>
    <button
      v-if="set" type="button" class="mr-1 grid size-7 shrink-0 place-items-center rounded-full hover:bg-hover focus-visible:-outline-offset-2 max-md:size-11"
      :aria-label="FILTERS.remove(label)" data-test="chip-remove" @click="remove"
    >
      <span aria-hidden="true">×</span>
    </button>
  </span>
</template>
