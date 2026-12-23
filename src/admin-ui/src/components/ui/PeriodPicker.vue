<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref } from 'vue'
import { useMedia } from '@/composables/useMedia'
import { formatShortDate } from '@/utils/format'
import { FILTERS } from '@/utils/labels'
import { periodRange } from '@/utils/period'
import AppIcon from './AppIcon.vue'
import UiButton from './UiButton.vue'
import UiDialog from './UiDialog.vue'

/**
 * The period of a filter bar (layout rules in docs/admin-ui.md, rule 2): a button that says the period and its dates, and
 * a list of a page's own periods (`presets`, keys of `FILTERS.periods`), by default the last 7 and 30 days, this month and
 * a custom range. The range is used when *Use these dates* is pressed, so half a range is never read. On a phone the list
 * is a sheet.
 */
const props = withDefaults(
  defineProps<{ period: string; from?: string; to?: string; idPrefix: string; presets?: readonly string[] }>(),
  { from: '', to: '', presets: () => ['7d', '30d', 'month', 'custom'] },
)
const emit = defineEmits<{ (e: 'change', value: { period: string; from: string; to: string }): void }>()

const phone = useMedia('(max-width: 767px)')
const open = ref(false)
const root = ref<HTMLElement | null>(null)
const button = ref<HTMLButtonElement | null>(null)
/** The dates being chosen. */
const draft = reactive({ from: '', to: '' })
const ready = computed(() => draft.from !== '' && draft.to !== '')
const shown = computed(() => props.presets.filter((p) => p !== 'custom'))
const name = (period: string) => FILTERS.periods[period] ?? period

/** "17–23 Dec", "28 Nov – 4 Dec", "23 Dec". */
function dates(period: string): string {
  if (period === '24h') return FILTERS.upToNow
  const range = periodRange(period, props.from, props.to)
  const [a, b] = [range.from, range.to].map((d) => formatShortDate(`${d}T12:00:00`)) as [string, string]
  if (a === b) return a
  const [dayA, monthA] = a.split(' ')
  return monthA === b.split(' ')[1] ? `${dayA}–${b}` : `${a} – ${b}`
}

function toggle(): void {
  if (open.value) return close()
  Object.assign(draft, periodRange(props.period, props.from, props.to))
  open.value = true
  if (!phone.value) void nextTick(() => root.value?.querySelector<HTMLElement>('[role=dialog] [aria-pressed=true], [role=dialog] input')?.focus())
}
/** The sheet gives focus back itself. */
function close(): void {
  open.value = false
  if (!phone.value) void nextTick(() => button.value?.focus())
}
function choose(period: string): void {
  emit('change', { period, from: '', to: '' })
  close()
}
function useDates(): void {
  if (!ready.value) return
  emit('change', { period: 'custom', ...draft })
  close()
}
function onFocusOut(e: FocusEvent): void {
  if (!phone.value && e.relatedTarget && !root.value?.contains(e.relatedTarget as Node)) open.value = false
}
/** A press on something that takes no focus: `focusout` then has nowhere to say it went. */
function onPress(e: Event): void {
  if (open.value && !phone.value && !root.value?.contains(e.target as Node)) open.value = false
}
onMounted(() => document.addEventListener('pointerdown', onPress, true))
onBeforeUnmount(() => document.removeEventListener('pointerdown', onPress, true))
</script>

<template>
  <div ref="root" class="relative shrink-0" data-test="period-picker" @focusout="onFocusOut">
    <button
      ref="button" type="button" class="btn h-ctl bg-surface px-3 text-small text-fg shadow-inset-input hover:bg-surface-2" aria-haspopup="dialog" :aria-expanded="open"
      data-control data-test="period" @click="toggle"
    >
      <span class="sr-only">{{ FILTERS.period }}: </span>{{ period === 'custom' ? dates('custom') : name(period) }}
      <span v-if="period !== 'custom'" class="font-normal text-fg-3 max-xl:hidden">{{ dates(period) }}</span><AppIcon name="unfold_more" :size="16" class="text-fg-3" />
    </button>
    <component
      :is="phone ? UiDialog : 'div'" v-if="open" v-bind="phone ? { open: true, title: FILTERS.period } : { role: 'dialog', 'aria-label': FILTERS.period }"
      :class="phone ? '' : 'material-overlay absolute left-0 top-full z-drawer mt-1 w-80 rounded-card p-2 shadow-2'" @update:open="close" @keydown.esc.stop.prevent="close"
    >
      <ul class="m-0 list-none p-0">
        <li v-for="p in shown" :key="p">
          <button
            type="button" class="flex min-h-9 w-full items-center gap-2 rounded-control px-3 text-left text-small hover:bg-hover max-md:min-h-11" :aria-pressed="period === p" :data-test="`period-${p}`"
            @click="choose(p)"
          >
            <span :class="period === p ? 'font-semibold' : ''">{{ name(p) }}</span><span class="ml-auto text-fg-3">{{ dates(p) }}</span>
            <AppIcon name="check" :size="18" :class="period === p ? 'text-accent-ink' : 'invisible'" />
          </button>
        </li>
      </ul>
      <!-- Not a form of its own: the filter bar is one. Enter in a date uses the dates, as in a form. -->
      <div v-if="presets.includes('custom')" class="mt-2 grid grid-cols-2 gap-2 border-t border-border px-3 pb-2 pt-3" data-test="period-custom">
        <label class="grid gap-1 text-caption text-fg-2">{{ FILTERS.from }}<input :id="`${idPrefix}-from`" v-model="draft.from" type="date" class="field-input !px-2" :max="draft.to || undefined" @keydown.enter.prevent="useDates" /></label>
        <label class="grid gap-1 text-caption text-fg-2">{{ FILTERS.to }}<input :id="`${idPrefix}-to`" v-model="draft.to" type="date" class="field-input !px-2" :min="draft.from || undefined" @keydown.enter.prevent="useDates" /></label>
        <UiButton class="col-span-2" :disabled="!ready" data-test="use-dates" @click="useDates">{{ FILTERS.useDates }}</UiButton>
      </div>
    </component>
  </div>
</template>
