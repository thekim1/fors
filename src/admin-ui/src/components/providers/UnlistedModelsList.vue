<script setup lang="ts">
import { ref } from 'vue'
import { api } from '@/api'
import type { UnlistedModel, UnlistedModelUse, UnlistedSeverity } from '@/api/types'
import { useModelsStore } from '@/stores/models'
import { formatDate, formatNumber } from '@/utils/format'
import { KIND_LABEL, plural, type Tone } from '@/utils/labels'
import { problemMessage } from '@/utils/problem'
import InlineError from '../ui/InlineError.vue'
import SelectField from '../ui/SelectField.vue'
import UiBadge from '../ui/UiBadge.vue'
import UiButton from '../ui/UiButton.vue'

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
const replacing = ref<string | null>(null)
const replacement = ref('')

/** Models of the same kind the gateway can use: enabled and offered by their provider. The server checks the provider too. */
const candidates = (m: UnlistedModel) =>
  models.items
    .filter((x) => x.id !== m.id && x.kind === m.kind && x.isEnabled && (!x.unlistedSince || x.unlistedAcknowledged))
    .map((x) => ({ value: x.id, label: `${x.publicName} (${x.providerName})` }))
    .sort((a, b) => a.label.localeCompare(b.label))

const usesText = (uses: UnlistedModelUse[]): string =>
  uses.map((u) => `${u.name}${!u.isEnabled ? ' (disabled)' : !u.hasWorkingTarget ? ' (no working target)' : ''}`).join(', ')

async function act(m: UnlistedModel, action: () => Promise<string>): Promise<void> {
  busy.value = m.id
  rowError.value = null
  done.value = null
  try {
    const text = await action()
    done.value = { id: m.id, text }
    replacing.value = null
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

function startReplace(m: UnlistedModel): void {
  replacing.value = replacing.value === m.id ? null : m.id
  replacement.value = ''
  rowError.value = null
}

const replace = (m: UnlistedModel) =>
  act(m, async () => {
    const result = await api.models.replace(m.id, replacement.value)
    const changed = [...result.routes.map((r) => `route ${r}`), ...result.routingRules.map((r) => `rule ${r}`)]
    return changed.length
      ? `Replaced in ${changed.join(', ')}; ${m.publicName} is disabled.`
      : `${m.publicName} is disabled; no route or rule used it.`
  })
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
          <UiButton v-if="m.isEnabled" size="sm" :loading="busy === m.id && replacing !== m.id" @click="disable(m)">
            Disable<span class="sr-only"> {{ m.publicName }}</span>
          </UiButton>
          <UiButton size="sm" :aria-expanded="replacing === m.id" @click="startReplace(m)">
            Replace<span class="sr-only"> {{ m.publicName }}</span>
          </UiButton>
          <UiButton size="sm" variant="quiet" :disabled="busy === m.id" @click="acknowledge(m, !m.acknowledged)">
            {{ m.acknowledged ? 'Flag again' : 'Keep as it is' }}<span class="sr-only"> {{ m.publicName }}</span>
          </UiButton>
        </span>
      </div>

      <div v-if="replacing === m.id" class="flex flex-col gap-3 rounded-input bg-surface-2 p-3">
        <p class="m-0 text-small text-fg-2">
          Every route and routing rule that uses {{ m.publicName }} will use the model you choose instead, and {{ m.publicName }} is disabled.
          <template v-if="m.keys">Keys that name {{ m.publicName }} in their allowed models are not changed.</template>
          Add the new model first if it is not in the list.
        </p>
        <SelectField
          v-model="replacement"
          :label="`Replace ${m.publicName} with`"
          :options="candidates(m)"
          placeholder="Choose a model"
          :hint="candidates(m).length ? undefined : `No other enabled ${KIND_LABEL[m.kind].toLowerCase()} model is available.`"
        />
        <div class="flex justify-end gap-2">
          <UiButton size="sm" variant="quiet" @click="replacing = null">Cancel</UiButton>
          <UiButton size="sm" variant="primary" :disabled="!replacement" :loading="busy === m.id" @click="replace(m)">Replace</UiButton>
        </div>
      </div>

      <InlineError v-if="rowError?.id === m.id" :message="problemMessage(rowError.error)" />
      <p v-if="done?.id === m.id" class="m-0 text-small text-ok" role="status">{{ done.text }}</p>
    </li>
  </ul>
</template>
