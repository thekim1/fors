<script setup lang="ts">
import { computed } from 'vue'
import type { SharedNameProblem } from '@/api/types'
import { plural } from '@/utils/labels'
import ConfirmDialog from '../ui/ConfirmDialog.vue'

/** Asked before a model gets a name another provider already uses: clients must then name the provider (docs/providers-and-models.md). */
const props = defineProps<{
  open: boolean
  problems: SharedNameProblem[]
  /** Repeats the save with the confirmation; the dialog shows the error when it rejects. */
  action: () => Promise<unknown>
}>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void }>()

const title = computed(() => (props.problems.length === 1 ? `Another provider already has ${props.problems[0]!.name}` : `Other providers already have ${props.problems.length} of these names`))
const rules = computed(() => new Set(props.problems.flatMap((p) => p.routingRules)).size)
const keys = computed(() => props.problems.reduce((sum, p) => sum + p.keys, 0))
/** What follows by itself, e.g. "2 routing rules and 1 key". */
const following = computed(() => [rules.value && plural(rules.value, 'routing rule'), keys.value && plural(keys.value, 'key')].filter(Boolean).join(' and '))
</script>

<template>
  <ConfirmDialog :open="open" :title="title" icon="warning" tone="warn" confirm-label="Use the name anyway" :action="action" @update:open="emit('update:open', $event)">
    <span class="flex flex-col gap-3">
      <span>Clients that call {{ problems.length === 1 ? 'the name' : 'one of the names' }} without a provider get an error from now on. They must call:</span>
      <span class="flex max-h-60 flex-col gap-1 overflow-auto">
        <span v-for="p in problems" :key="p.added" class="flex flex-col rounded-chip bg-surface-2 px-3 py-2 text-small">
          <span>The model you have:</span>
          <span class="break-all font-mono text-fg">{{ p.existing }}</span>
          <span class="mt-1">The new one:</span>
          <span class="break-all font-mono text-fg">{{ p.added }}</span>
        </span>
      </span>
      <span v-if="following">{{ following }} will name the provider, so they keep the model they use today.</span>
      <span>To keep a name working for clients, cancel and create a route with that name first.</span>
    </span>
  </ConfirmDialog>
</template>
