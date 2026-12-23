<script setup lang="ts">
import { computed, nextTick, ref, useId, watch } from 'vue'
import { FILTERS } from '@/utils/labels'
import { filterGroups, headingOf, MOST_SHOWN, valueText, type BarFilter, type FilterItem } from './filterBox'
import FilterItemText from './FilterItemText.vue'
import { NO_PASSWORD_MANAGER } from './noAutofill'

/**
 * The filter bar's box on a wide screen (layout rules in docs/admin-ui.md, rule 2): the filters that are set, each with an
 * × of its own, and one field that finds a choice of any filter ("chat": the keys, models and endpoints with it). Without
 * a text it lists the filters, to choose one first.
 *
 * An editable combobox with a list box (APG): focus stays in the field, the arrow keys move, Enter chooses, Esc goes back
 * and then closes, and Backspace in the empty field takes the last filter away.
 */
const props = defineProps<{ filters: BarFilter[]; values: Record<string, string>; clearable: boolean }>()
const emit = defineEmits<{ (e: 'set', key: string, value: string): void; (e: 'clear'): void }>()

const id = useId()
const root = ref<HTMLElement | null>(null)
const input = ref<HTMLInputElement | null>(null)
const list = ref<HTMLElement | null>(null)
const open = ref(false)
const text = ref('')
/** The filter whose choices are listed; none lists them all. */
const oneKey = ref('')
const at = ref(0)

const one = computed(() => props.filters.find((f) => f.key === oneKey.value))
const chosen = computed(() => props.filters.filter((f) => props.values[f.key]))
const groups = computed(() => (open.value ? filterGroups(props.filters, text.value, one.value) : []))
const items = computed(() => groups.value.flatMap((g) => g.items))
const current = computed(() => items.value[at.value])
const places = computed(() => new Map(items.value.map((item, n) => [item, n])))
const optionId = (item: FilterItem) => `${id}-option-${places.value.get(item)}`
watch([text, oneKey, open], () => (at.value = 0))

const label = computed(() => (one.value ? (one.value.options ? FILTERS.search(headingOf(one.value)) : one.value.label) : FILTERS.add))
const placeholder = computed(() => {
  if (one.value) return one.value.options ? label.value : (one.value.hint ?? one.value.any)
  return chosen.value.length ? FILTERS.add : FILTERS.by(props.filters.map((f) => f.label))
})
const empty = computed(() => (one.value && !one.value.options ? FILTERS.type : FILTERS.none(text.value.trim())))

const focus = () => void nextTick(() => input.value?.focus())
function back(): void {
  text.value = ''
  oneKey.value = ''
}
function close(): void {
  open.value = false
  back()
}
function choices(key: string, words = ''): void {
  text.value = words
  oneKey.value = key
  open.value = true
  focus()
}
function pick(item: FilterItem): void {
  if (item.kind === 'filter') return choices(item.filter.key)
  if (item.kind === 'more') return choices(item.filter.key, text.value)
  emit('set', item.filter.key, item.kind === 'text' ? item.text : item.option.value)
  close()
  focus()
}
function remove(key: string): void {
  emit('set', key, '')
  focus()
}

function onKey(e: KeyboardEvent): void {
  if (e.isComposing) return
  if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
    e.preventDefault()
    const count = items.value.length
    if (!open.value) open.value = true
    else if (count) at.value = (at.value + (e.key === 'ArrowDown' ? 1 : count - 1)) % count
    void nextTick(() => list.value?.querySelector('[aria-selected=true]')?.scrollIntoView?.({ block: 'nearest' }))
  } else if (e.key === 'Enter') {
    e.preventDefault()
    if (current.value) pick(current.value)
    else open.value = true
  } else if (e.key === 'Escape' && open.value) {
    e.preventDefault()
    e.stopPropagation()
    if (one.value) back()
    else close()
  } else if (e.key === 'Backspace' && !text.value) {
    const last = chosen.value.at(-1)
    if (one.value) back()
    else if (last) remove(last.key)
  }
}
/** Focus left the box: Tab, or a press elsewhere. A press in the list keeps it in the field. */
function onFocusOut(e: FocusEvent): void {
  if (!root.value?.contains(e.relatedTarget as Node | null)) close()
}
</script>

<template>
  <div ref="root" class="relative min-w-0" @focusout="onFocusOut">
    <!-- Not a control itself: a press beside the field goes to the field. -->
    <!-- eslint-disable-next-line vuejs-accessibility/click-events-have-key-events, vuejs-accessibility/no-static-element-interactions -->
    <div
      class="flex min-h-ctl items-start gap-1 rounded-control bg-surface px-1 py-1 shadow-inset-input has-[input:focus-visible]:outline-2 has-[input:focus-visible]:outline-offset-2 has-[input:focus-visible]:outline-(--focus) has-[input:focus-visible]:outline-solid"
      data-control data-test="filter-box" @click.self="input?.focus()"
    >
      <div class="flex min-w-0 flex-1 flex-wrap items-center gap-1">
        <span
          v-for="f in chosen" :key="f.key" class="inline-flex h-7 min-w-0 max-w-80 items-center rounded-chip bg-accent-soft text-small text-accent-ink"
          :data-filter="f.key" :data-test="`chip-${f.label}`"
        >
          <button type="button" class="h-full min-w-0 truncate rounded-chip pl-2 hover:underline" :aria-label="FILTERS.change(f.label, valueText(f, values[f.key]!))" data-test="chip-edit" @click="choices(f.key)">
            {{ f.label }}: <span class="font-semibold">{{ valueText(f, values[f.key]!) }}</span>
          </button>
          <button type="button" class="grid size-7 shrink-0 place-items-center rounded-chip hover:bg-hover" :aria-label="FILTERS.remove(f.label)" data-test="chip-remove" @click="remove(f.key)">
            <span aria-hidden="true">×</span>
          </button>
        </span>
        <span v-if="one" class="inline-flex h-7 shrink-0 items-center rounded-chip px-2 text-small font-semibold shadow-inset-input" data-test="filter-one">{{ one.label }}:</span>
        <input
          ref="input" v-model="text" type="text" role="combobox" autocomplete="off" spellcheck="false" v-bind="NO_PASSWORD_MANAGER"
          :aria-label="label" aria-autocomplete="list" :aria-controls="`${id}-list`" :aria-expanded="open" :aria-activedescendant="current ? optionId(current) : undefined"
          :placeholder="placeholder" class="h-7 w-24 min-w-24 flex-1 text-ellipsis bg-transparent px-2 text-small placeholder:text-fg-3 focus-visible:outline-none" data-test="filter-input"
          @click="open = true" @input="open = true" @keydown="onKey"
        />
      </div>
      <button v-if="clearable" type="button" class="btn h-7 shrink-0 px-2.5 text-small text-fg-2 hover:bg-hover hover:text-fg" data-test="clear-filters" @click="close(); emit('clear')">{{ FILTERS.clear }}</button>
    </div>
    <!-- A press in the list must not take focus from the field. -->
    <!-- eslint-disable-next-line vuejs-accessibility/no-static-element-interactions -->
    <div v-show="open" class="material-overlay absolute left-0 top-full z-drawer mt-1 w-[480px] max-w-full overflow-hidden rounded-card shadow-2" data-test="filter-popup" @mousedown.prevent>
      <div :id="`${id}-list`" ref="list" role="listbox" :aria-label="one ? headingOf(one) : FILTERS.title" class="max-h-[min(460px,60dvh)] overflow-y-auto overscroll-contain p-1.5">
        <div v-for="(g, gi) in groups" :key="g.key" role="group" :aria-labelledby="`${id}-group-${gi}`" :class="gi ? 'mt-1 border-t border-border pt-1' : ''">
          <p :id="`${id}-group-${gi}`" class="px-3 pb-1 pt-1.5 text-caption text-fg-3">{{ !g.filter ? FILTERS.list : g.filter.options ? FILTERS.found(headingOf(g.filter), g.found, g.of) : g.filter.label }}</p>
          <!-- The keyboard acts on the choices from the field (aria-activedescendant), so they take no focus or keys. -->
          <!-- eslint-disable-next-line vuejs-accessibility/click-events-have-key-events, vuejs-accessibility/interactive-supports-focus -->
          <div
            v-for="item in g.items" :id="optionId(item)" :key="item.key" role="option" :aria-selected="current === item" :data-option="item.key"
            class="flex min-h-9 cursor-pointer items-center gap-3 rounded-control px-3 py-1 text-small" :class="current === item ? 'bg-hover' : ''"
            @mousemove="at = places.get(item) ?? 0" @click="pick(item)"
          >
            <FilterItemText :item="item" :text="text" :value="values[item.filter.key] ?? ''" />
          </div>
        </div>
      </div>
      <p v-if="one && (groups[0]?.found ?? 0) > MOST_SHOWN" class="border-t border-border px-4 py-2 text-caption text-fg-3">{{ FILTERS.tooMany(MOST_SHOWN) }}</p>
      <p v-if="!items.length" class="px-4 pb-5 pt-2 text-center text-small text-fg-2">{{ empty }}</p>
    </div>
    <p class="sr-only" role="status">{{ !open || !text.trim() ? '' : items.length ? FILTERS.choices(items.length) : empty }}</p>
  </div>
</template>
