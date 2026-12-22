<script setup lang="ts">
import { COMMON, UNSAVED } from '@/utils/labels'
import AppIcon from './AppIcon.vue'
import ModalDialog from './ModalDialog.vue'

/**
 * `unsaved` is the form's count of unsaved changes (useDirty): closing by ×, Esc, the backdrop or the footer's `close`
 * (its Cancel) asks first while there are any (layout rule 7). Saving closes with `update:open` directly. `mono`: the subtitle is an id
 * or a technical name.
 */
const props = withDefaults(defineProps<{ open: boolean; title: string; subtitle?: string; wide?: boolean; description?: string; unsaved?: number; mono?: boolean }>(), { unsaved: 0 })
const emit = defineEmits<{ (e: 'update:open', value: boolean): void }>()

function close(): void {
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
      <button type="button" :aria-label="COMMON.close" class="grid h-ctl w-ctl flex-none place-items-center rounded-control text-fg-2 hover:bg-hover" @click="close">
        <AppIcon name="close" />
      </button>
    </header>
    <!-- Focusable, so a keyboard can scroll a long drawer with nothing focusable in it (a key's details; WCAG 2.1.1, axe's
         scrollable-region-focusable). It comes after the header, so the first control a drawer focuses is unchanged. -->
    <div class="min-h-0 flex-1 overflow-auto px-6 py-5 outline-none focus-visible:shadow-[inset_0_0_0_2px_var(--focus)]" tabindex="0"><slot /></div>
    <footer v-if="$slots.footer" class="flex flex-wrap items-center gap-2 border-t border-border p-4 px-6 pb-[max(16px,env(safe-area-inset-bottom))]"><slot name="footer" :close="close" /></footer>
  </ModalDialog>
</template>
