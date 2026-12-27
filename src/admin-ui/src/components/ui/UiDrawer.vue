<script setup lang="ts">
import { nextTick, ref, watch } from 'vue'
import { COMMON, UNSAVED } from '@/utils/labels'
import AppIcon from './AppIcon.vue'
import ModalDialog from './ModalDialog.vue'
import UiButton from './UiButton.vue'

/**
 * `unsaved` is the form's count of unsaved changes (useDirty): closing by ×, Esc, the backdrop or the footer's `close`
 * (its Cancel) asks first while there are any (layout rule 7). Saving closes with `update:open` directly. `mono`: the subtitle is an id
 * or a technical name.
 *
 * With a `help` slot the header has a Help button, since the page's own is out of reach behind the drawer. Help covers the
 * content, which stays as it is, and gets the `labels` of the field that last had the focus: its own, then those of the groups around it.
 */
const props = withDefaults(defineProps<{ open: boolean; title: string; subtitle?: string; wide?: boolean; description?: string; unsaved?: number; mono?: boolean }>(), { unsaved: 0 })
const emit = defineEmits<{ (e: 'update:open', value: boolean): void }>()

const body = ref<HTMLElement | null>(null)
const helpButton = ref<HTMLButtonElement | null>(null)
const helping = ref(false)
const labels = ref<string[]>([])
let field: HTMLElement | null = null

/** The texts that name a field, without "(optional)". A checkbox's label has its description too, so its parts count one by one. */
function labelsOf(element: HTMLElement): string[] {
  const names: (string | null | undefined)[] = [...((element as HTMLInputElement).labels ?? [])]
    .flatMap((l) => [l.textContent, ...[...l.querySelectorAll('span')].map((s) => s.textContent)])
  for (let at: HTMLElement | null = element; at && at !== body.value; at = at.parentElement) {
    names.push(at.getAttribute('aria-label'))
    if (at instanceof HTMLFieldSetElement) names.push(at.querySelector('legend')?.textContent)
  }
  return names.flatMap((n) => (n?.trim() ? [n.replace(/\(.*?\)/g, '').trim()] : []))
}

function openHelp(): void {
  labels.value = field?.isConnected ? labelsOf(field) : []
  helping.value = true
}
function closeHelp(): void {
  helping.value = false
  void nextTick(() => (field?.isConnected ? field : helpButton.value)?.focus())
}
watch(() => props.open, () => {
  helping.value = false
  field = null
})

function close(): void {
  if (helping.value) return closeHelp()
  if (props.unsaved > 0 && !window.confirm(UNSAVED.closeDrawer(props.unsaved))) return
  emit('update:open', false)
}
</script>

<template>
  <ModalDialog
    v-slot="{ titleId, descriptionId }"
    :open="open"
    class="material-overlay inset-y-0 right-0 flex h-dvh w-full flex-col text-fg"
    :class="wide ? 'max-w-drawer-form' : 'max-w-drawer'"
    @update:open="$event ? emit('update:open', true) : close()"
  >
    <header class="flex items-start justify-between gap-4 border-b border-border p-6 pb-5">
      <div class="flex min-w-0 flex-col items-start gap-2">
        <slot name="badge" />
        <h2 :id="titleId" class="text-title-2 outline-none">{{ title }}</h2>
        <span v-if="subtitle" class="text-small text-fg-3" :class="{ 'font-mono': mono }">{{ subtitle }}</span>
        <p :id="descriptionId" class="sr-only">{{ description ?? title }}</p>
      </div>
      <!-- Close comes first in the code, so that it is still what the drawer focuses when it opens. -->
      <div class="flex flex-none flex-row-reverse items-center gap-1">
        <button type="button" :aria-label="helping ? COMMON.closeHelp : COMMON.close" class="grid h-ctl w-ctl flex-none place-items-center rounded-control text-fg-2 hover:bg-hover" @click="close">
          <AppIcon name="close" />
        </button>
        <button
          v-if="$slots.help" ref="helpButton" type="button" :aria-expanded="helping"
          class="flex h-ctl items-center gap-2 rounded-control px-3 text-small text-fg-2 hover:bg-hover hover:text-fg aria-expanded:bg-hover aria-expanded:text-fg" data-test="drawer-help"
          @click="helping ? closeHelp() : openHelp()"
        >
          <AppIcon name="help" />{{ COMMON.help }}
        </button>
      </div>
    </header>
    <!-- Focusable, so a keyboard can scroll a long drawer with nothing focusable in it (a key's details; WCAG 2.1.1, axe's
         scrollable-region-focusable). It comes after the header, so the first control a drawer focuses is unchanged. -->
    <div class="relative min-h-0 flex-1">
      <div
        ref="body" class="h-full overflow-auto px-6 py-5 outline-none focus-visible:shadow-[inset_0_0_0_2px_var(--focus)]" :class="{ invisible: helping }" :inert="helping" tabindex="0"
        @focusin="field = $event.target === body ? field : ($event.target as HTMLElement)"
      ><slot /></div>
      <div v-if="helping" class="absolute inset-0"><slot name="help" :labels="labels" /></div>
    </div>
    <footer v-if="helping" class="border-t border-border p-4 px-6 pb-[max(16px,env(safe-area-inset-bottom))]"><UiButton @click="closeHelp">{{ COMMON.closeHelp }}</UiButton></footer>
    <footer v-else-if="$slots.footer" class="flex flex-wrap items-center gap-2 border-t border-border p-4 px-6 pb-[max(16px,env(safe-area-inset-bottom))]"><slot name="footer" :close="close" /></footer>
  </ModalDialog>
</template>
