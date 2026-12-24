<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue'
import { api } from '@/api'
import { useDirty } from '@/composables/useDirty'
import type { DataResidency, Model, ModelKind, ParameterProfile, Price, Provider, ProviderAuthMode, SharedNameProblem } from '@/api/types'
import { DATA_RESIDENCIES, MODEL_KINDS, PARAMETER_PROFILES } from '@/api/types'
import { fromStore, useEdited } from '@/composables/useEdited'
import { useFormErrors } from '@/composables/useFormErrors'
import { useLatest } from '@/composables/useLatest'
import { useModelsStore } from '@/stores/models'
import { useUiStore } from '@/stores/ui'
import { formatDate, formatDateTime, formatUsd } from '@/utils/format'
import { AUTH_MODE_LABEL, KIND_LABEL, MENU, MODEL_FEATURES, NO_PRICE, PARAMETER_PROFILE_LABEL, RESIDENCY, featureLabel } from '@/utils/labels'
import { sharedNameProblem } from '@/utils/problem'
import { retirement } from '@/utils/retirement'
import { toggled } from '@/utils/toggled'
import { parseInteger } from '@/utils/validation'
import AsyncState from '../ui/AsyncState.vue'
import CheckField from '../ui/CheckField.vue'
import DataTable, { type Column } from '../ui/DataTable.vue'
import FieldGroup from '../ui/FieldGroup.vue'
import FormError from '../shared/FormError.vue'
import InlineError from '../ui/InlineError.vue'
import InUseLinks from '../shared/InUseLinks.vue'
import MenuButton from '../ui/MenuButton.vue'
import SelectField from '../ui/SelectField.vue'
import TextAreaField from '../ui/TextAreaField.vue'
import TextField from '../ui/TextField.vue'
import ToggleChip from '../ui/ToggleChip.vue'
import UiBadge from '../ui/UiBadge.vue'
import UiButton from '../ui/UiButton.vue'
import UiDrawer from '../ui/UiDrawer.vue'
import AddPriceDialog from './AddPriceDialog.vue'
import ImpactDialog from './ImpactDialog.vue'
import ImpactSummary from './ImpactSummary.vue'
import PriceFields from './PriceFields.vue'
import ReplaceModelDialog from './ReplaceModelDialog.vue'
import SharedNameDialog from './SharedNameDialog.vue'
import { hasImpact, type ImpactChange } from './impact'
import { emptyPriceDraft, formatAudioPrice, isPriceDraftEmpty, toNewPrice, validatePrice, type PriceErrors } from './priceDraft'

const props = defineProps<{ open: boolean; model: Model | null; providers: Provider[] }>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void; (e: 'deleted'): void }>()

const models = useModelsStore()
const ui = useUiStore()
const { errors, formError, inUse, changed, clear, validate, applyServerError } = useFormErrors({
  providerId: 'model-provider',
  name: 'model-name',
  upstreamModel: 'model-upstream',
  kind: 'model-kind',
  parameterProfile: 'model-profile',
  contextWindow: 'model-context',
  maxOutputTokens: 'model-max-output',
  residency: 'model-residency',
  publisher: 'model-publisher',
  requestBaseUrl: 'model-request-url',
  requestAuthMode: 'model-request-auth',
  retiresOn: 'model-retires-on',
})

const providerId = ref('')
const name = ref('')
const upstreamModel = ref('')
const kind = ref<ModelKind>('Chat')
const parameterProfile = ref<ParameterProfile>('Standard')
const contextWindow = ref('')
const maxOutputTokens = ref('')
const isEnabled = ref(true)
const autoUpdatePrice = ref(true)
const description = ref('')
const baseModel = ref('')
/** '' = the provider's. */
const residency = ref<DataResidency | ''>('')
const publisher = ref('')
const requestBaseUrl = ref('')
/** '' = as the provider does. */
const requestAuthMode = ref<ProviderAuthMode | ''>('')
const features = ref<string[]>([])
/** The admin's retirement date (yyyy-mm-dd); '' = the provider's. */
const retiresOn = ref('')
const busy = ref(false)
const priceDraft = ref(emptyPriceDraft())
const unpriced = computed(() => (props.model ? !props.model.currentPrice : isPriceDraftEmpty(priceDraft.value)))
const priceErrors = ref<PriceErrors>({})
const prices = ref<Price[]>([])
const pricesLoading = ref(false)
const pricesError = ref<unknown>(null)
const addPrice = ref(false)

/** What uses the model: shown in the form, and read again before a change that can break something. */
const { data: impact, error: impactError, loading: impactLoading, load: loadImpact } = useLatest(() => api.models.impact(props.model!.id))
const asking = ref<ImpactChange | null>(null)
const replacing = ref(false)
async function replaced(): Promise<void> {
  await models.load()
  emit('update:open', false)
}
async function askDelete(): Promise<void> {
  await loadImpact()
  asking.value = 'delete'
}

const featureOptions = computed(() => [...new Set([...MODEL_FEATURES, ...features.value])])
function toggleFeature(f: string, on: boolean): void {
  features.value = toggled(features.value, f, on)
}
const providerOptions = computed(() => props.providers.map((p) => ({ value: p.id, label: p.displayName ?? p.name })))
const kindOptions = MODEL_KINDS.map((v) => ({ value: v, label: KIND_LABEL[v] }))
const profileOptions = PARAMETER_PROFILES.map((v) => ({ value: v, label: PARAMETER_PROFILE_LABEL[v] }))
const priceColumns: Column[] = [
  { key: 'from', label: 'Effective from' },
  { key: 'input', label: 'Input', align: 'right' },
  { key: 'cached', label: 'Cached', align: 'right' },
  { key: 'cacheWrite', label: 'Cache write', align: 'right' },
  { key: 'output', label: 'Output', align: 'right' },
  { key: 'audio', label: 'Audio duration', align: 'right' },
  { key: 'audioTokens', label: 'Audio tokens in / out', align: 'right' },
  { key: 'image', label: 'Image', align: 'right' },
  { key: 'page', label: 'Document page', align: 'right' },
  { key: 'megapixel', label: 'Image megapixel', align: 'right' },
  { key: 'source', label: 'Source' },
]

const provider = computed(() => props.providers.find((p) => p.id === (props.model?.providerId ?? providerId.value)))
const azure = computed(() => provider.value?.type === 'AzureAIFoundry' || provider.value?.type === 'AzureOpenAI')
const foundry = computed(() => provider.value?.type === 'AzureAIFoundry')
/** A reranker on Azure AI Foundry is called at its publisher's API, not the OpenAI v1 API: it has an address of its own. */
const foundryRerank = computed(() => foundry.value && kind.value === 'Rerank')
const residencyOptions = computed(() => [
  { value: '', label: provider.value ? `Provider’s (${RESIDENCY[provider.value.residency].label})` : 'Provider’s' },
  ...DATA_RESIDENCIES.map((v) => ({ value: v, label: `${RESIDENCY[v].glyph} ${RESIDENCY[v].label}` })),
])
const residencyHint = computed(() =>
  residency.value
    ? `${RESIDENCY[residency.value].description} Routing, keys’ residencies, personal data and the residency header use this instead of the provider’s.`
    : 'Where the model processes data. One Foundry resource can hold global, data zone and regional deployments: set this when the deployment does not process data where the provider does (Discover models suggests it from the deployment type).',
)
const authOptions = computed(() => [
  { value: '', label: provider.value ? `As the provider (${AUTH_MODE_LABEL[provider.value.authMode]})` : 'As the provider' },
  ...(['ApiKeyHeader', 'Bearer'] as const).map((v) => ({ value: v, label: AUTH_MODE_LABEL[v] })),
])
/** Where a saved reranker is called, as the server derives it; the form may have unsaved changes. */
const requestAddressHint = computed(() => {
  const saved = props.model?.rerankBaseUrl
  return saved
    ? `Requests go to ${saved}/rerank. Leave empty to use https://<resource>.services.ai.azure.com/providers/<publisher>/v2; only an address on the provider’s resource is used, since its key is sent.`
    : 'Optional. Empty: https://<resource>.services.ai.azure.com/providers/<publisher>/v2 (the gateway appends /rerank). Only an address on the provider’s resource is used, since its key is sent.'
})
const badge = computed(() => (props.model ? retirement(props.model) : null))
const retiresOnHint = computed(() => {
  const published = props.model?.providerRetiresOn
  if (!published) return 'Optional. When the provider stops serving the model. Fors reads it from Anthropic, OpenAI and GDM; set it for other providers.'
  return retiresOn.value
    ? `Your date is used. ${props.model!.providerName} says ${formatDate(published)}; empty the field to use that.`
    : `${props.model!.providerName} says ${formatDate(published)}, checked every night. Enter a date only to use your own instead.`
})
/** A saved Foundry reranker the gateway cannot route: no publisher and no address. */
const missingAddress = computed(() => !!props.model && foundryRerank.value && props.model.kind === 'Rerank' && !props.model.rerankBaseUrl)

const autoUpdateDescription = computed(() => {
  if (provider.value && !provider.value.priceList) return 'This provider has no price list, so you set the price.'
  if (azure.value && provider.value?.autoUpdatePrices)
    return 'Azure prices depend on region and deployment type, so you set the price (discovery suggests Azure’s list price). models.dev fills it only while the model has none; Claude follows the models.dev price.'
  if (provider.value && !provider.value.autoUpdatePrices) return 'Turned off for the whole provider, so you set the price. Turn it on in the provider to use this.'
  return 'Updated daily from the provider’s list price when the model is listed. Turn off to set your own price, for example an agreed discount.'
})
/** Why Add price is off: the model follows the list, as last saved. */
const followsList = computed(() => props.model?.priceMode === 'List')

async function loadPrices(): Promise<void> {
  if (!props.model) return
  pricesLoading.value = true
  pricesError.value = null
  try {
    prices.value = await models.prices(props.model.id)
  } catch (e) {
    pricesError.value = e
  } finally {
    pricesLoading.value = false
  }
}

// Closing with unsaved changes asks first (UiDrawer's `unsaved`); the form's saved state is what it opened with.
const { edited, start, loadNew } = useEdited<Model>(fromStore(models), fill)
const { changes: unsaved, reset: markSaved } = useDirty(() => ({
  providerId: providerId.value, name: name.value, upstreamModel: upstreamModel.value, kind: kind.value, parameterProfile: parameterProfile.value,
  contextWindow: contextWindow.value, maxOutputTokens: maxOutputTokens.value, isEnabled: isEnabled.value, autoUpdatePrice: autoUpdatePrice.value,
  description: description.value, baseModel: baseModel.value, residency: residency.value, publisher: publisher.value,
  requestBaseUrl: requestBaseUrl.value, requestAuthMode: requestAuthMode.value, features: features.value, retiresOn: retiresOn.value,
  newPrice: addPrice.value ? JSON.stringify(priceDraft.value) : null,
}))

watch(
  () => props.open,
  (open) => {
    if (!open) return
    start(props.model)
    prices.value = []
    asking.value = null
    replacing.value = false
    if (props.model) void loadImpact()
    void loadPrices()
  },
  { immediate: true },
)

function fill(m: Model | null): void {
  clear()
  providerId.value = m?.providerId ?? props.providers[0]?.id ?? ''
  name.value = m?.name ?? ''
  upstreamModel.value = m?.upstreamModel ?? ''
  kind.value = m?.kind ?? 'Chat'
  parameterProfile.value = m?.parameterProfile ?? 'Standard'
  contextWindow.value = m?.contextWindow != null ? String(m.contextWindow) : ''
  maxOutputTokens.value = m?.maxOutputTokens != null ? String(m.maxOutputTokens) : ''
  isEnabled.value = m?.isEnabled ?? true
  autoUpdatePrice.value = m?.autoUpdatePrice ?? true
  description.value = m?.description ?? ''
  baseModel.value = m?.baseModel ?? ''
  residency.value = m?.residencyOverride ?? ''
  publisher.value = m?.publisher ?? ''
  requestBaseUrl.value = m?.requestBaseUrl ?? ''
  requestAuthMode.value = m?.requestAuthMode ?? ''
  features.value = [...(m?.features ?? [])]
  retiresOn.value = m?.retiresOnOverride ?? ''
  priceDraft.value = emptyPriceDraft()
  priceErrors.value = {}
  void nextTick(markSaved)
}

function requestUrlProblem(): string | false {
  const value = requestBaseUrl.value.trim()
  if (!foundryRerank.value || value === '') return false
  return /^https?:\/\/[^\s/]+/i.test(value) ? false : 'Enter an absolute address, e.g. https://<resource>.services.ai.azure.com/providers/cohere/v2.'
}

function contextProblem(): string | false {
  if (contextWindow.value.trim() === '') return false
  const value = parseInteger(contextWindow.value) ?? NaN
  return Number.isInteger(value) && value >= 1 ? false : 'Enter a whole number of tokens, 1 or higher.'
}

function outputProblem(): string | false {
  if (maxOutputTokens.value.trim() === '') return false
  const value = parseInteger(maxOutputTokens.value) ?? NaN
  if (!Number.isInteger(value) || value < 1) return 'Enter a whole number of tokens, 1 or higher.'
  const window = parseInteger(contextWindow.value) ?? NaN
  return contextWindow.value.trim() !== '' && Number.isInteger(window) && value > window ? 'The output limit cannot be larger than the context window.' : false
}

const sharedName = ref<SharedNameProblem | null>(null)

/**
 * `impactSeen`: the user saw what the change affects. `sharedName`: they accepted that another provider has the name; then
 * an error is the dialog's to show.
 */
async function submit(confirmed: { impactSeen?: boolean; sharedName?: boolean } = {}): Promise<void> {
  if (busy.value) return
  const ok = validate({
    providerId: !props.model && !providerId.value && 'Choose the provider that serves this model.',
    name: !name.value.trim() && 'Give the model a name.',
    upstreamModel: !upstreamModel.value.trim() && 'Enter the model name the provider expects.',
    contextWindow: contextProblem(),
    maxOutputTokens: outputProblem(),
    requestBaseUrl: requestUrlProblem(),
  })
  const withPrice = !props.model && !isPriceDraftEmpty(priceDraft.value)
  priceErrors.value = withPrice ? validatePrice(priceDraft.value) : {}
  if (!ok || Object.keys(priceErrors.value).length > 0) return
  busy.value = true
  const renamed = name.value.trim() !== edited.value?.name
  try {
    const change: ImpactChange | null = !edited.value ? null
      : edited.value.isEnabled && !isEnabled.value ? 'disable'
      : name.value.trim().toLowerCase() !== edited.value.name.toLowerCase() ? 'rename' : null
    if (change && !confirmed.impactSeen) {
      const found = await loadImpact()
      if (!found || hasImpact(found)) {
        asking.value = change
        return
      }
    }
    const body = {
      name: name.value.trim(),
      upstreamModel: upstreamModel.value.trim(),
      kind: kind.value,
      parameterProfile: parameterProfile.value,
      contextWindow: parseInteger(contextWindow.value),
      maxOutputTokens: parseInteger(maxOutputTokens.value),
      isEnabled: isEnabled.value,
      features: features.value,
      autoUpdatePrice: autoUpdatePrice.value,
      description: description.value.trim(),
      baseModel: baseModel.value.trim(),
      residency: residency.value || null,
      retiresOn: retiresOn.value,
      // A request address and authentication belong to a Foundry reranker only; otherwise they are removed.
      requestBaseUrl: foundryRerank.value ? requestBaseUrl.value.trim() : '',
      requestAuthMode: foundryRerank.value && requestAuthMode.value ? requestAuthMode.value : null,
      ...(foundry.value ? { publisher: publisher.value.trim() } : {}),
      ...(confirmed.sharedName ? { confirmSharedName: true } : {}),
    }
    if (edited.value) await models.update(edited.value.id, { ...body, version: edited.value.version })
    else await models.create({ ...body, providerId: providerId.value, ...(withPrice ? { price: toNewPrice(priceDraft.value) } : {}) })
    // Another provider's model may have got or lost its provider/ prefix (publicName).
    if (renamed && models.loaded) await models.load()
    ui.notify('Model saved')
    emit('update:open', false)
  } catch (e) {
    if (confirmed.sharedName) throw e
    sharedName.value = sharedNameProblem(e)
    if (!sharedName.value) applyServerError(e)
  } finally {
    busy.value = false
  }
}

async function remove(): Promise<void> {
  if (!props.model) return
  await models.remove(props.model.id)
  ui.notify('Model deleted')
  emit('deleted')
  emit('update:open', false)
}

async function priceAdded(): Promise<void> {
  await loadPrices()
}
</script>

<template>
  <UiDrawer :unsaved="unsaved" wide :open="open" :title="model ? 'Edit model' : 'New model'" mono :subtitle="model?.name" @update:open="emit('update:open', $event)">
    <template v-if="model" #badge>
      <span class="flex flex-wrap gap-1.5">
        <UiBadge :tone="model.isEnabled ? 'ok' : 'neutral'" :label="model.isEnabled ? 'Enabled' : 'Disabled'" />
        <UiBadge v-if="badge" :tone="badge.tone" :label="badge.label" />
      </span>
    </template>
    <form id="model-form" class="flex flex-col gap-5" novalidate @submit.prevent="submit()">
      <FormError :message="formError" :changed="changed" :load="loadNew"><InUseLinks :problem="inUse" /></FormError>
      <SelectField v-if="!model" id="model-provider" v-model="providerId" label="Provider" :options="providerOptions" placeholder="Choose a provider" :error="errors.providerId" />
      <TextField id="model-name" v-model="name" label="Name" mono :error="errors.name" hint="The name clients can request directly." />
      <TextField id="model-upstream" v-model="upstreamModel" label="Upstream model" mono :error="errors.upstreamModel" hint="The model or deployment name at the provider." />
      <TextField
        v-if="azure"
        id="model-base"
        v-model="baseModel"
        label="Base model"
        mono
        hint="The model behind the deployment, e.g. gpt-4.1 or claude-sonnet-4-5, when the deployment has a name of its own. Finds its details and price; a Claude model is sent to the resource’s Anthropic API. Filled by Discover models."
      />
      <SelectField id="model-kind" v-model="kind" label="Kind" :options="kindOptions" :error="errors.kind" />
      <SelectField id="model-residency" v-model="residency" label="Residency" :options="residencyOptions" :error="errors.residency" :hint="residencyHint" />
      <TextField
        v-if="foundry"
        id="model-publisher"
        v-model="publisher"
        label="Publisher"
        :error="errors.publisher"
        hint="Who publishes the model behind the deployment, e.g. Cohere. A reranker is called at …/providers/<publisher>/v2. Filled by Discover models."
      />
      <template v-if="foundryRerank">
        <TextField id="model-request-url" v-model="requestBaseUrl" label="Request address" mono :error="errors.requestBaseUrl" :hint="requestAddressHint" />
        <SelectField
          id="model-request-auth"
          v-model="requestAuthMode"
          label="Request authentication"
          :options="authOptions"
          :error="errors.requestAuthMode"
          hint="How the provider’s key is sent to the reranker."
        />
        <InlineError v-if="missingAddress" message="This reranker has no request address, so it is not routed. Enter its publisher or a request address." />
      </template>
      <SelectField id="model-profile" v-model="parameterProfile" label="Parameter profile" :options="profileOptions" :error="errors.parameterProfile" />
      <TextAreaField id="model-description" v-model="description" label="Description" :rows="2" hint="Optional. Shown in the catalogue. Filled from the provider's list when empty." />
      <div class="grid grid-cols-2 gap-4 max-md:grid-cols-1">
        <TextField id="model-context" v-model="contextWindow" short label="Context window (tokens)" type="number" min="1" inputmode="numeric" hint="Optional." :error="errors.contextWindow" />
        <TextField
          id="model-max-output"
          v-model="maxOutputTokens"
          short
          label="Output limit (tokens)"
          type="number"
          min="1"
          inputmode="numeric"
          hint="Optional. The longest answer the model can give; handed to clients on /v1/models. Filled from models.dev when empty."
          :error="errors.maxOutputTokens"
        />
      </div>
      <FieldGroup legend="Capabilities" hint="What the model can do. Filled in automatically when you add it with Discover models.">
        <div class="flex flex-wrap gap-2">
          <ToggleChip v-for="f in featureOptions" :key="f" :label="featureLabel(f)" :model-value="features.includes(f)" @update:model-value="toggleFeature(f, $event)" />
        </div>
      </FieldGroup>
      <TextField id="model-retires-on" v-model="retiresOn" type="date" short label="Retirement date" :error="errors.retiresOn" :hint="retiresOnHint" />
      <CheckField v-model="isEnabled" label="Enabled" description="Turn off to stop routing to this model." />
      <p v-if="unpriced" class="m-0 -mt-2 text-small text-warn" role="status">{{ NO_PRICE }}</p>
      <CheckField
        v-model="autoUpdatePrice"
        label="Price from the provider's list"
        :description="autoUpdateDescription"
        :disabled="!!provider && (!provider.priceList || !provider.autoUpdatePrices)"
      />
      <FieldGroup v-if="!model" legend="Price" hint="Optional. You can add it later.">
        <PriceFields v-model="priceDraft" :errors="priceErrors" id-prefix="model-price" />
      </FieldGroup>
    </form>

    <section v-if="model" class="mt-8 flex flex-col gap-3 border-t border-border pt-6" aria-labelledby="model-used-by">
      <h3 id="model-used-by" class="text-heading">Used by</h3>
      <AsyncState :loading="impactLoading" :error="impactError" :empty="!impact" @retry="loadImpact">
        <ImpactSummary v-if="impact && hasImpact(impact)" :impact="impact" />
        <p v-else class="m-0 text-small text-fg-2">No route, routing rule or key uses it, and it had no requests in the last 7 days.</p>
      </AsyncState>
    </section>

    <section v-if="model" class="mt-8 flex flex-col gap-3 border-t border-border pt-6" aria-labelledby="model-prices">
      <div class="flex items-center justify-between gap-3">
        <h3 id="model-prices" class="text-heading">Price history</h3>
        <UiButton size="sm" icon="add" :disabled="followsList" @click="addPrice = true">Add price</UiButton>
      </div>
      <p v-if="followsList" class="m-0 text-small text-fg-2">
        The price follows the provider's list (<span class="font-mono">{{ model.priceListKey }}</span>) and is updated daily. To set your own, turn off
        <em>Price from the provider's list</em> and save.
      </p>
      <p v-else-if="model.priceMode === 'Unlisted'" class="m-0 text-small text-fg-2">
        Not in the provider's price list, so you set the price. If the model is added to the list, its list price takes over.
      </p>
      <p class="text-small text-fg-3">USD per 1M tokens; audio duration in USD per second, minute or hour; images in USD per picture or megapixel; document conversion in USD per page. A dash means cache writes are billed at the input price, audio tokens as text tokens, images per token, or no page/megapixel price.</p>
      <AsyncState :loading="pricesLoading" :error="pricesError" :empty="prices.length === 0" empty-text="No price yet. Usage of this model is not costed." @retry="loadPrices">
        <DataTable :columns="priceColumns" :rows="prices" :row-key="(p) => p.effectiveFrom" caption="Price history">
          <template #cell-from="{ row }">{{ formatDateTime(row.effectiveFrom) }}</template>
          <template #cell-input="{ row }">{{ formatUsd(row.inputPerMillionUsd) }}</template>
          <template #cell-cached="{ row }">{{ formatUsd(row.cachedInputPerMillionUsd) }}</template>
          <template #cell-cacheWrite="{ row }">{{ row.cacheWriteInputPerMillionUsd != null ? formatUsd(row.cacheWriteInputPerMillionUsd) : '—' }}</template>
          <template #cell-output="{ row }">{{ formatUsd(row.outputPerMillionUsd) }}</template>
          <template #cell-audio="{ row }">{{ row.audioPerMinuteUsd ? formatAudioPrice(row.audioPerMinuteUsd) : '—' }}</template>
          <template #cell-image="{ row }">{{ row.perImageUsd ? formatUsd(row.perImageUsd) : '—' }}</template>
          <template #cell-page="{ row }">{{ row.perPageUsd ? formatUsd(row.perPageUsd) : '—' }}</template>
          <template #cell-megapixel="{ row }">{{ row.perMegapixelUsd ? formatUsd(row.perMegapixelUsd) : '—' }}</template>
          <template #cell-source="{ row }"><span :class="row.source ? 'font-mono text-small' : ''">{{ row.source ?? 'Admin' }}</span></template>
          <template #cell-audioTokens="{ row }">
            {{ row.audioInputPerMillionUsd ? formatUsd(row.audioInputPerMillionUsd) : '—' }} / {{ row.audioOutputPerMillionUsd ? formatUsd(row.audioOutputPerMillionUsd) : '—' }}
          </template>
        </DataTable>
      </AsyncState>
    </section>

    <template #footer="{ close }">
      <UiButton variant="primary" type="submit" form="model-form" :loading="busy">{{ model ? 'Save changes' : 'Create model' }}</UiButton>
      <UiButton @click="close">Cancel</UiButton>
      <MenuButton
        v-if="model" class="ml-auto" :label="MENU.more(model.name)"
        :items="[
          { key: 'replace', label: unsaved ? 'Replace model… (save or undo your changes first)' : 'Replace model…', icon: 'swap_horiz', disabled: unsaved > 0 },
          { key: 'delete', label: 'Delete model…', icon: 'delete', danger: true },
        ]"
        @select="$event === 'replace' ? (replacing = true) : askDelete()"
      />
    </template>

    <SharedNameDialog :open="sharedName !== null" :problems="sharedName ? [sharedName] : []" :action="() => submit({ impactSeen: true, sharedName: true })" @update:open="sharedName = null" />
    <AddPriceDialog v-model:open="addPrice" :model="model" @saved="priceAdded" />
    <ReplaceModelDialog v-if="model" v-model:open="replacing" :model="model" @replaced="replaced" />
    <ImpactDialog
      v-if="model" :open="asking !== null" :change="asking ?? 'disable'" of="model" :name="model.publicName" :impact="impact" :error="impactError"
      :action="asking === 'delete' ? remove : () => submit({ impactSeen: true })" @update:open="asking = null"
    />
  </UiDrawer>
</template>
