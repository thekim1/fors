<script setup lang="ts">
import { ref } from 'vue'
import { api } from '@/api'
import type { UnlistedModel, UnlistedModelUse, UnlistedSeverity } from '@/api/types'
import { useModelsStore } from '@/stores/models'
import { formatDate, formatNumber } from '@/utils/format'
import { KIND_LABEL, plural, type Tone } from '@/utils/labels'
import { problemMessage } from '@/utils/problem'
import InlineError from '../ui/InlineError.vue'
import UiBadge from '../ui/UiBadge.vue'
import UiButton from '../ui/UiButton.vue'
import ReplaceModelDialog from './ReplaceModelDialog.vue'

/**
 * Models their provider no longer lists, with what they affect and what an admin can do about them
 * (docs/model-availability.md, "What an admin can do"). Shared by Discover models and the review dialog.
 */
const props = defineProps<{ items: UnlistedModel[] }>()
const emit = defineEmits<{ (e: 'changed'): void }>()

const SEVERITY: Record<UnlistedSeverity, { label: string; tone: Tone }> = {
  Critical: { label: 'Requests fail', tone: 'danger' },
  Warning: { label: 'Needs a decision', tone: 'warn' },
  Notice: { label: 'No impact', tone: 'neutral' },
}

const models = useModelsStore()
const busy = ref<string | null>(null)
const rowError = ref<{ id: string; error: unknown } | null>(null)
const done = ref<{ id: string; text: string } | null>(null)
const replacing = ref<UnlistedModel | null>(null)

const usesText = (uses: UnlistedModelUse[]): string =>
  uses.map((u) => `${u.name}${!u.isEnabled ? ' (disabled)' : !u.hasWorkingTarget ? ' (no working target)' : ''}`).join(', ')

async function act(m: UnlistedModel, action: () => Promise<string>): Promise<void> {
  busy.value = m.id
  rowError.value = null
  done.value = null
  try {
    const text = await action()
    done.value = { id: m.id, text }
    await models.load()
    emit('changed')
  } catch (e) {
    rowError.value = { id: m.id, error: e }
  } finally {
    busy.value = null
  }
}

const disable = (m: UnlistedModel) =>
  act(m, async () => {
    await api.models.setEnabled(m.id, false)
    return `${m.publicName} is disabled. Routes use their other targets.`
  })

const acknowledge = (m: UnlistedModel, on: boolean) =>
  act(m, async () => {
    await api.models.acknowledgeUnlisted(m.id, on)
    return on ? `${m.publicName} is kept as it is.` : `${m.publicName} is flagged again.`
  })

async function replaced(): Promise<void> {
  await models.load()
  emit('changed')
}
</script>

<template>
  <ul class="flex flex-col divide-y divide-border rounded-input border border-border" aria-label="Models no longer offered">
    <li v-for="m in props.items" :key="m.id" class="flex flex-col gap-2 px-3 py-3">
      <div class="flex flex-wrap items-start gap-3">
        <span class="flex min-w-0 flex-1 flex-col gap-0.5">
          <span class="flex flex-wrap items-center gap-2">
            <span class="break-all font-mono text-small font-medium">{{ m.publicName }}</span>
            <UiBadge :tone="SEVERITY[m.severity].tone" :label="SEVERITY[m.severity].label" />
            <UiBadge v-if="!m.isEnabled" tone="neutral" label="Disabled" />
            <UiBadge v-if="m.acknowledged" tone="neutral" label="Kept as it is" />
          </span>
          <span class="text-caption text-fg-3">
            {{ KIND_LABEL[m.kind] }} · sent as <span class="font-mono">{{ m.upstreamModel }}</span> · {{ m.providerName }} has not listed it since {{ formatDate(m.unlistedSince) }}
          </span>
          <span v-if="m.routes.length" class="text-caption text-fg-2">Routes: {{ usesText(m.routes) }}</span>
          <span v-if="m.routingRules.length" class="text-caption text-fg-2">Routing rules: {{ usesText(m.routingRules) }}</span>
          <span v-if="m.keys || m.requests7d" class="text-caption text-fg-2">
            <template v-if="m.keys">Named by {{ plural(m.keys, 'key') }}. </template>
            <template v-if="m.requests7d">{{ formatNumber(m.requests7d) }} requests in the last 7 days.</template>
          </span>
        </span>
        <span class="flex flex-wrap gap-2">
          <UiButton v-if="m.isEnabled" size="sm" :loading="busy === m.id" @click="disable(m)">
            Disable<span class="sr-only"> {{ m.publicName }}</span>
          </UiButton>
          <UiButton size="sm" @click="replacing = m">
            Replace…<span class="sr-only"> {{ m.publicName }}</span>
          </UiButton>
          <UiButton size="sm" variant="quiet" :disabled="busy === m.id" @click="acknowledge(m, !m.acknowledged)">
            {{ m.acknowledged ? 'Flag again' : 'Keep as it is' }}<span class="sr-only"> {{ m.publicName }}</span>
          </UiButton>
        </span>
      </div>

      <InlineError v-if="rowError?.id === m.id" :message="problemMessage(rowError.error)" />
      <p v-if="done?.id === m.id" class="m-0 text-small text-ok" role="status">{{ done.text }}</p>
    </li>
  </ul>
  <ReplaceModelDialog v-if="replacing" open :model="replacing" @update:open="replacing = null" @replaced="replaced" />
</template>
