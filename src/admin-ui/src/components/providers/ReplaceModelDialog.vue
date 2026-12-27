<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue'
import { api } from '@/api'
import type { ModelKind, ReplaceModelResult } from '@/api/types'
import { useLatest } from '@/composables/useLatest'
import { useModelsStore } from '@/stores/models'
import { useProvidersStore } from '@/stores/providers'
import { KIND_LABEL, plural } from '@/utils/labels'
import { mapFieldErrors, problemMessage } from '@/utils/problem'
import CheckField from '../ui/CheckField.vue'
import InlineError from '../ui/InlineError.vue'
import SelectField from '../ui/SelectField.vue'
import UiButton from '../ui/UiButton.vue'
import UiDialog from '../ui/UiDialog.vue'
import UseLink from '../shared/UseLink.vue'

/**
 * Puts another model in a model's place (docs/providers-and-models.md, "Replacing a model"). Choosing the new model shows
 * what changes; the server makes that list the way it makes the change, and the result is shown the same way.
 */
const props = defineProps<{ open: boolean; model: { id: string; publicName: string; kind: ModelKind } }>()
/** `replaced` comes when the dialog is closed after a replacement, so that the result can be read first. */
const emit = defineEmits<{ (e: 'update:open', value: boolean): void; (e: 'replaced'): void }>()

const models = useModelsStore()
const replacementId = ref('')
const updateKeys = ref(false)
const busy = ref(false)
const failed = ref<unknown>(null)
const done = ref<ReplaceModelResult | null>(null)
const { data: preview, error: previewError, loading, load: loadPreview, clear: clearPreview } =
  useLatest((id: string) => api.models.replace(props.model.id, { replacementId: id, dryRun: true }))

const providers = useProvidersStore()
/** Models of the same kind the gateway can use: enabled, offered by their provider, and the provider neither disabled nor drained. */
const candidates = computed(() => {
  const off = new Set(providers.items.filter((p) => !p.isEnabled || p.isDrained).map((p) => p.id))
  return models.items
    .filter((x) => !off.has(x.providerId) && x.id !== props.model.id && x.kind === props.model.kind && x.isEnabled && (!x.unlistedSince || x.unlistedAcknowledged))
    .map((x) => ({ value: x.id, label: `${x.publicName} (${x.providerName})` }))
    .sort((a, b) => a.label.localeCompare(b.label))
})
const newName = computed(() => models.items.find((x) => x.id === replacementId.value)?.publicName ?? 'the new model')
const shown = computed(() => done.value ?? preview.value)
const uses = computed(() => [
  ...(shown.value?.routes ?? []).map((u) => ({ ...u, kind: 'route' as const, label: 'Route' })),
  ...(shown.value?.routingRules ?? []).map((u) => ({ ...u, kind: 'rule' as const, label: 'Routing rule' })),
])
/** Keys whose allowed models name the old model and not the new one: the choice adds it. */
const limitedToOld = computed(() => (shown.value?.keys ?? []).filter((k) => k.limit === 'Model'))
/** Keys whose provider or residency limit leaves the new model out: never changed from here. */
const limitedElsewhere = computed(() => (shown.value?.keys ?? []).filter((k) => k.limit !== 'Model'))
/** Why the server does not take the model, else what went wrong. */
const reason = (e: unknown): string => mapFieldErrors(e, ['replacementId']).replacementId ?? problemMessage(e)
const keysUpdated = computed(() => limitedToOld.value.some((k) => k.updated))

watch(
  () => props.open,
  (open) => {
    if (!open) return
    if (!providers.loaded) void providers.load()
    replacementId.value = ''
    updateKeys.value = false
    failed.value = null
    done.value = null
    clearPreview()
  },
  { immediate: true },
)
watch(replacementId, (id) => {
  failed.value = null
  if (id) void loadPreview(id)
})

async function replace(): Promise<void> {
  busy.value = true
  failed.value = null
  try {
    done.value = await api.models.replace(props.model.id, { replacementId: replacementId.value, updateKeys: updateKeys.value })
    // The button that was pressed is gone: keep the focus in the dialog, next to the result.
    void nextTick(() => document.getElementById('replace-close')?.focus())
  } catch (e) {
    failed.value = e
  } finally {
    busy.value = false
  }
}

function close(): void {
  emit('update:open', false)
  if (done.value) emit('replaced')
}
</script>

<template>
  <UiDialog :open="open" :title="done ? `${model.publicName} is replaced` : `Replace ${model.publicName}`" :dismissible="!busy" @update:open="close">
    <template #description>
      <p v-if="done" class="m-0" role="status">{{ newName }} is used instead, and {{ model.publicName }} is disabled.</p>
      <p v-else class="m-0">
        Routes and routing rules use the model you choose instead, and {{ model.publicName }} is disabled. Clients that call {{ model.publicName }} by name get an
        error and must change.
      </p>
    </template>

    <SelectField
      v-if="!done" v-model="replacementId" :label="`Replace ${model.publicName} with`" :options="candidates" placeholder="Choose a model" :disabled="busy"
      :hint="candidates.length ? undefined : `No other enabled ${KIND_LABEL[model.kind].toLowerCase()} model is available. Add one first.`"
    />
    <p v-if="loading" class="m-0 text-small text-fg-2" role="status">Checking what changes…</p>
    <InlineError v-if="previewError" :message="reason(previewError)" />

    <div v-if="shown" class="flex flex-col gap-4 text-small text-fg-2" data-test="changes">
      <div class="flex flex-col gap-1">
        <p class="m-0 font-medium text-fg">{{ done ? 'Changed' : 'Will change' }}</p>
        <ul v-if="uses.length" class="m-0 flex max-h-40 list-none flex-col gap-1 overflow-auto p-0">
          <li v-for="u in uses" :key="u.id">{{ u.label }} <UseLink :id="u.id" :kind="u.kind" :name="u.name" /></li>
        </ul>
        <p v-else class="m-0">No route or routing rule {{ done ? 'used' : 'uses' }} it.</p>
      </div>

      <div v-if="limitedToOld.length" class="flex flex-col gap-1">
        <p class="m-0 font-medium" :class="keysUpdated ? 'text-fg' : 'text-warn'">
          {{ keysUpdated ? `${plural(limitedToOld.length, 'key')} can now use ${newName}` : `${plural(limitedToOld.length, 'key')} may use ${model.publicName} but not ${newName}` }}
        </p>
        <ul class="m-0 flex max-h-40 list-none flex-col gap-1 overflow-auto p-0">
          <li v-for="k in limitedToOld" :key="k.id"><UseLink :id="k.id" kind="key" :name="k.name" />, {{ k.team }}</li>
        </ul>
        <CheckField
          v-if="!done" v-model="updateKeys" :disabled="busy" :label="`Also let ${limitedToOld.length === 1 ? 'this key' : `these ${limitedToOld.length} keys`} use ${newName}`"
          :description="`Otherwise their requests to ${newName} are refused until someone changes ${limitedToOld.length === 1 ? 'the key' : 'the keys'}.`"
        />
      </div>

      <div v-if="limitedElsewhere.length" class="flex flex-col gap-1">
        <p class="m-0 font-medium text-warn">{{ plural(limitedElsewhere.length, 'key') }} cannot use {{ newName }} because of other limits</p>
        <ul class="m-0 flex max-h-40 list-none flex-col gap-1 overflow-auto p-0">
          <li v-for="k in limitedElsewhere" :key="k.id"><UseLink :id="k.id" kind="key" :name="k.name" />, {{ k.team }} ({{ k.limit === 'Provider' ? 'its allowed providers' : 'its data residency' }})</li>
        </ul>
        <p class="m-0">These limits are never changed from here. Open a key to change it.</p>
      </div>
    </div>
    <InlineError v-if="failed" :message="reason(failed)" />

    <template #actions>
      <UiButton v-if="done" id="replace-close" variant="primary" @click="close">Close</UiButton>
      <template v-else>
        <UiButton @click="close">Cancel</UiButton>
        <UiButton variant="primary" :disabled="!preview" :loading="busy" @click="replace">Replace model</UiButton>
      </template>
    </template>
  </UiDialog>
</template>
