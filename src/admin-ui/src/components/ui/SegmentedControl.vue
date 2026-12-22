<script setup lang="ts" generic="T extends string | number | boolean">
import AppIcon from './AppIcon.vue'

export interface SegmentOption<V> {
  value: V
  label: string
  count?: number
  /** Shown instead of the label, which stays the button's name and tooltip. */
  icon?: string
  /** Cannot be chosen now; say why next to the control. */
  disabled?: boolean
}

const props = withDefaults(
  defineProps<{
    options: SegmentOption<T>[]
    modelValue: T
    label: string
    /** `filter` uses aria-pressed buttons; `radio` uses a radiogroup for form values. */
    mode?: 'filter' | 'radio'
    full?: boolean
  }>(),
  { mode: 'filter' },
)
const emit = defineEmits<{ (e: 'update:modelValue', value: T): void }>()

function onKey(event: KeyboardEvent, index: number): void {
  if (props.mode !== 'radio') return
  const step = event.key === 'ArrowRight' || event.key === 'ArrowDown' ? 1 : event.key === 'ArrowLeft' || event.key === 'ArrowUp' ? -1 : 0
  if (!step) return
  event.preventDefault()
  const count = props.options.length
  let to = (index + step + count) % count
  while (to !== index && props.options[to]?.disabled) to = (to + step + count) % count
  const next = props.options[to]
  if (next && to !== index) {
    emit('update:modelValue', next.value)
    const group = (event.currentTarget as HTMLElement).parentElement
    requestAnimationFrame(() => group?.querySelectorAll<HTMLElement>('[role=radio]')[to]?.focus())
  }
}
</script>

<template>
  <div data-control :role="mode === 'radio' ? 'radiogroup' : 'group'" :aria-label="label" class="flex gap-0.5 rounded-control bg-sunken p-[3px]" :class="full ? 'w-full' : 'w-fit max-w-full flex-wrap max-md:flex-nowrap max-md:overflow-x-auto'">
    <button
      v-for="(option, index) in options"
      :key="String(option.value)"
      type="button"
      :role="mode === 'radio' ? 'radio' : undefined"
      :aria-pressed="mode === 'filter' ? modelValue === option.value : undefined"
      :aria-disabled="option.disabled || undefined"
      :aria-checked="mode === 'radio' ? modelValue === option.value : undefined"
      :tabindex="mode === 'radio' && modelValue !== option.value ? -1 : undefined"
      class="inline-flex h-[calc(var(--ctl)-6px)] items-center justify-center gap-1.5 whitespace-nowrap rounded-chip text-small font-medium"
      :class="[modelValue === option.value ? 'bg-surface text-fg shadow-1' : option.disabled ? 'cursor-not-allowed text-fg-3' : 'text-fg-2 hover:text-fg', full ? 'flex-1' : '', option.icon ? 'w-[calc(var(--ctl)-6px)]' : 'px-3']"
      :aria-label="option.icon ? option.label : undefined"
      :title="option.icon ? option.label : undefined"
      @click="option.disabled || emit('update:modelValue', option.value)"
      @keydown="onKey($event, index)"
    >
      <AppIcon v-if="option.icon" :name="option.icon" :size="18" /><template v-else>{{ option.label }}</template><span v-if="option.count !== undefined" class="tabular text-fg-3">{{ option.count }}</span>
    </button>
  </div>
</template>
