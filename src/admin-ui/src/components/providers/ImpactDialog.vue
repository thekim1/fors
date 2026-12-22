<script setup lang="ts">
import { computed } from 'vue'
import type { Impact } from '@/api/types'
import { inUseProblem, problemMessage } from '@/utils/problem'
import InUseLinks from '../shared/InUseLinks.vue'
import ConfirmDialog from '../ui/ConfirmDialog.vue'
import InlineError from '../ui/InlineError.vue'
import ImpactSummary from './ImpactSummary.vue'
import { hasImpact, inTheWay, type ImpactChange } from './impact'

/**
 * Asked before a model or provider is disabled, drained, renamed or deleted: what uses it, and what stops
 * (docs/providers-and-models.md, "Before a change"). When routes or rules must be changed first, it says so instead.
 */
const props = defineProps<{
  open: boolean
  change: ImpactChange
  of: 'model' | 'provider'
  name: string
  /** Read before the dialog opens. Null when it could not be read (`error`): the admin may still go on. */
  impact: Impact | null
  error?: unknown
  /** E.g. "Delete provider and 3 models". */
  confirmLabel?: string
  /** What else goes with it, e.g. a provider's models. */
  detail?: string
  action: () => Promise<unknown>
}>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void }>()

const VERB: Record<ImpactChange, string> = { disable: 'Disable', drain: 'Drain', rename: 'Rename', delete: 'Delete' }
const blocked = computed(() => !!props.impact && inTheWay(props.impact, props.change, props.of))
const stops = computed(() => props.change === 'disable' || props.change === 'drain')
const intro = computed(() => {
  if (blocked.value) {
    const other = props.of === 'model' && props.change === 'delete' ? ', or use Replace model to move them all to another model' : ''
    return `Change these routes and routing rules first, then ${props.change} the ${props.of}${other}.`
  }
  if (props.change === 'delete') return 'It is removed for good. Usage already recorded is kept.'
  if (props.change === 'rename')
    return props.of === 'model'
      ? 'Clients must use the new name. Routes keep the model. Keys that list the old name must be changed by hand.'
      : 'Routing rules and keys follow to the new name. Clients that name the provider must change.'
  return `The gateway stops sending requests to it at once, until you ${props.change === 'drain' ? 'resume' : 'enable'} it again.`
})
</script>

<template>
  <ConfirmDialog
    :open="open" :title="blocked ? `${name} is still used` : `${VERB[change]} ${name}?`" :confirm-label="confirmLabel ?? `${VERB[change]} ${of}`"
    :danger="change === 'delete' && !blocked" :icon="change === 'delete' && !blocked ? undefined : 'warning'" :tone="change === 'delete' && !blocked ? undefined : 'warn'"
    :blocked="blocked" :action="action" @update:open="emit('update:open', $event)"
  >
    <div class="flex flex-col gap-3">
      <p class="m-0">{{ intro }}<template v-if="detail && !blocked"> {{ detail }}</template></p>
      <InlineError v-if="error" tone="warn" title="Couldn’t check what uses it" :message="problemMessage(error)" />
      <ImpactSummary v-else-if="impact && hasImpact(impact)" :impact="impact" :show-stops="stops" />
      <p v-else class="m-0">No route, routing rule or key uses it, and it had no requests in the last 7 days.</p>
    </div>
    <template #problem="{ error: refused }"><InUseLinks :problem="inUseProblem(refused)" /></template>
  </ConfirmDialog>
</template>
