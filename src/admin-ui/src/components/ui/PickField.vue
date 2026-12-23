<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue'
import { FILTERS } from '@/utils/labels'
import { matching, MOST_SHOWN, valueItem, type BarFilter, type FilterItem, type FilterOption } from './filterBox'
import FilterItemText from './FilterItemText.vue'
import FormField from './FormField.vue'
import { NO_PASSWORD_MANAGER } from './noAutofill'

/**
 * One choice out of a list that can be long (teams, keys): a field that finds it by any words of its label or hint. A short,
 * fixed list is a SelectField. An editable combobox with a list box (APG): focus stays in the field, the arrow keys move, Enter
 * chooses and Esc closes the list. Leaving the field without choosing keeps the choice that was there.
 */
const props = defineProps<{
  id?: string
  label: string
  modelValue: string
  options: FilterOption[]
  placeholder?: string
  hint?: string
  error?: string | null
}>()
const emit = defineEmits<{ (e: 'update:modelValue', value: string): void }>()

const input = ref<HTMLInputElement | null>(null)
const popup = ref<HTMLElement | null>(null)
const open = ref(false)
/** What is typed; null while the field shows the choice. */
const typed = ref<string | null>(null)
const at = ref(0)

const chosen = computed(() => props.options.find((o) => o.value === props.modelValue))
const shown = computed(() => typed.value ?? (chosen.value ? [chosen.value.label, chosen.value.hint].filter(Boolean).join(' · ') : ''))
const found = computed(() => (open.value ? matching(props.options, typed.value ?? '') : []))
const list = computed<BarFilter>(() => ({ key: 'pick', label: props.label, any: '' }))
const items = computed<FilterItem[]>(() => found.value.slice(0, MOST_SHOWN).map((o) => valueItem(list.value, o)))
watch(typed, () => (at.value = 0))

const scrollTo = (selector: string) => void nextTick(() => popup.value?.querySelector(selector)?.scrollIntoView?.({ block: 'nearest' }))
function show(): void {
  if (open.value) return
  open.value = true
  at.value = Math.max(0, items.value.findIndex((i) => i.kind === 'value' && i.option.value === props.modelValue))
  void nextTick(() => popup.value?.scrollIntoView?.({ block: 'nearest' }))
  scrollTo('[aria-selected=true]')
}
function close(): void {
  open.value = false
  typed.value = null
}
function pick(item: FilterItem | undefined): void {
  if (item?.kind !== 'value') return
  emit('update:modelValue', item.option.value)
  close()
}
function onInput(e: Event): void {
  typed.value = (e.target as HTMLInputElement).value
  show()
}
function onKey(e: KeyboardEvent): void {
  if (e.isComposing) return
  if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
    e.preventDefault()
    if (!open.value) return show()
    const count = items.value.length
    if (count) at.value = (at.value + (e.key === 'ArrowDown' ? 1 : count - 1)) % count
    scrollTo('[aria-selected=true]')
  } else if (e.key === 'Enter' && open.value) {
    e.preventDefault() // chooses; it does not send the form
    pick(items.value[at.value])
  } else if (e.key === 'Escape' && open.value) {
    e.preventDefault() // closes the list, not the drawer around it
    e.stopPropagation()
    close()
  }
}
</script>

<template>
  <FormField :id="props.id" v-slot="{ id: fieldId, describedBy, invalid }" :label="label" :hint="hint" :error="error">
    <div class="relative">
      <input
        :id="fieldId" ref="input" :value="shown" type="text" role="combobox" autocomplete="off" spellcheck="false" v-bind="NO_PASSWORD_MANAGER"
        aria-autocomplete="list" :aria-controls="`${fieldId}-list`" :aria-expanded="open" :aria-activedescendant="items.length ? `${fieldId}-option-${at}` : undefined"
        :aria-invalid="invalid ? 'true' : undefined" :aria-describedby="describedBy" :placeholder="placeholder" class="field-input text-ellipsis"
        @focus="input?.select()" @click="show" @input="onInput" @keydown="onKey" @blur="close"
      />
      <!-- A press in the list must not take focus from the field. -->
      <!-- eslint-disable-next-line vuejs-accessibility/no-static-element-interactions -->
      <div v-show="open" ref="popup" class="material-overlay absolute inset-x-0 top-full z-drawer mt-1 overflow-hidden rounded-card shadow-2" data-test="pick-popup" @mousedown.prevent>
        <div :id="`${fieldId}-list`" role="listbox" :aria-label="label" class="max-h-[min(320px,40dvh)] overflow-y-auto overscroll-contain p-1.5">
          <!-- The keyboard acts on the choices from the field (aria-activedescendant), so they take no focus or keys. -->
          <!-- eslint-disable-next-line vuejs-accessibility/click-events-have-key-events, vuejs-accessibility/interactive-supports-focus -->
          <div
            v-for="(item, n) in items" :id="`${fieldId}-option-${n}`" :key="item.key" role="option" :aria-selected="n === at"
            class="flex min-h-ctl cursor-pointer items-center gap-3 rounded-control px-3 py-1.5 text-body" :class="n === at ? 'bg-hover' : ''"
            @mousemove="at = n" @click="pick(item)"
          >
            <FilterItemText :item="item" :text="typed ?? ''" :value="modelValue" phone />
          </div>
        </div>
        <p v-if="found.length > MOST_SHOWN" class="border-t border-border px-4 py-2 text-caption text-fg-3">{{ FILTERS.tooMany(MOST_SHOWN) }}</p>
        <p v-if="!items.length" class="px-4 pb-5 pt-2 text-center text-small text-fg-2">{{ typed ? FILTERS.none(typed.trim()) : FILTERS.nothing }}</p>
      </div>
      <p class="sr-only" role="status">{{ !open || !typed?.trim() ? '' : items.length ? FILTERS.choices(found.length) : FILTERS.none(typed.trim()) }}</p>
    </div>
  </FormField>
</template>
