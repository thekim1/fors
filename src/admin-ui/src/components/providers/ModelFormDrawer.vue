<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { api } from '@/api'
import { useDirty } from '@/composables/useDirty'
import type { Model, Provider, SharedNameProblem } from '@/api/types'
import { DATA_RESIDENCIES, MODEL_KINDS, PARAMETER_PROFILES } from '@/api/types'
import { fromStore, useEdited } from '@/composables/useEdited'
import { useFormErrors } from '@/composables/useFormErrors'
import { useLatest } from '@/composables/useLatest'
import { useModelsStore } from '@/stores/models'
import { useUiStore } from '@/stores/ui'
import { formatDate } from '@/utils/format'
import { AUTH_MODE_LABEL, KIND_LABEL, MENU, MODEL_FEATURES, NO_PRICE, PARAMETER_PROFILE_LABEL, RESIDENCY, featureLabel } from '@/utils/labels'
import { sharedNameProblem } from '@/utils/problem'
import { retirement } from '@/utils/retirement'
import { toggled } from '@/utils/toggled'
import FormHelp from '@/components/help/FormHelp.vue'
import AsyncState from '../ui/AsyncState.vue'
import CheckField from '../ui/CheckField.vue'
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
import ImpactDialog from './ImpactDialog.vue'
import ImpactSummary from './ImpactSummary.vue'
import ModelPrices from './ModelPrices.vue'
import PriceFields from './PriceFields.vue'
import ReplaceModelDialog from './ReplaceModelDialog.vue'
import SharedNameDialog from './SharedNameDialog.vue'
import { hasImpact, type ImpactChange } from './impact'
import { MODEL_FIELDS, fromModelDraft, modelErrors, toModelDraft } from './modelDraft'
import { emptyPriceDraft, isPriceDraftEmpty, toNewPrice, validatePrice, type PriceErrors } from './priceDraft'

const props = defineProps<{ open: boolean; model: Model | null; providers: Provider[] }>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void; (e: 'deleted'): void }>()

const models = useModelsStore()
const ui = useUiStore()
const { errors, formError, inUse, changed, clear, validate, applyServerError } = useFormErrors(MODEL_FIELDS)

const draft = ref(toModelDraft(null))
const busy = ref(false)
const priceDraft = ref(emptyPriceDraft())
const unpriced = computed(() => (props.model ? !props.model.currentPrice : isPriceDraftEmpty(priceDraft.value)))
const priceErrors = ref<PriceErrors>({})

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

const featureOptions = computed(() => [...new Set([...MODEL_FEATURES, ...draft.value.features])])
function toggleFeature(f: string, on: boolean): void {
  draft.value.features = toggled(draft.value.features, f, on)
}
const providerOptions = computed(() => props.providers.map((p) => ({ value: p.id, label: p.displayName ?? p.name })))
const kindOptions = MODEL_KINDS.map((v) => ({ value: v, label: KIND_LABEL[v] }))
const profileOptions = PARAMETER_PROFILES.map((v) => ({ value: v, label: PARAMETER_PROFILE_LABEL[v] }))

const provider = computed(() => props.providers.find((p) => p.id === (props.model?.providerId ?? draft.value.providerId)))
const azure = computed(() => provider.value?.type === 'AzureAIFoundry' || provider.value?.type === 'AzureOpenAI')
const foundry = computed(() => provider.value?.type === 'AzureAIFoundry')
const bedrock = computed(() => provider.value?.type === 'AmazonBedrock')
/** The upstream name says nothing about the model: an Azure deployment's own name, or an ARN of the organisation's in Amazon Bedrock. */
const hasBaseModel = computed(() => azure.value || (bedrock.value && (/^arn:/i.test(draft.value.upstreamModel.trim()) || draft.value.baseModel !== '')))
const upstreamHint = computed(() =>
  bedrock.value ? 'The model ID or inference profile, e.g. eu.anthropic.claude-opus-5-5, or the ARN of a profile of your own.'
  : provider.value?.type === 'VertexAI' ? 'The model’s ID, e.g. gemini-3.5-flash or claude-opus-5-5. Open models are named with their publisher: openai/gpt-oss-120b-maas.'
  : 'The model or deployment name at the provider.')
const foundryRerank = computed(() => foundry.value && draft.value.kind === 'Rerank')
const servedBy = computed(() => ({ foundry: foundry.value, foundryRerank: foundryRerank.value }))
const residencyOptions = computed(() => [
  { value: '', label: provider.value ? `Provider’s (${RESIDENCY[provider.value.residency].label})` : 'Provider’s' },
  ...DATA_RESIDENCIES.map((v) => ({ value: v, label: `${RESIDENCY[v].glyph} ${RESIDENCY[v].label}` })),
])
const residencyHint = computed(() =>
  draft.value.residency
    ? `${RESIDENCY[draft.value.residency].description} Routing, keys’ residencies, personal data and the residency header use this instead of the provider’s.`
    : bedrock.value ? 'Where the model processes data. Its name says so: eu. stays within the EU, while global. and other geographies do not and are External.'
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
  if (!published) return 'Optional. When the provider stops serving the model. Fors reads it from Amazon Bedrock, Anthropic, OpenAI and GDM; set it for other providers.'
  return draft.value.retiresOn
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
// Closing with unsaved changes asks first (UiDrawer's `unsaved`); the form's saved state is what it opened with.
const { edited, start, loadNew } = useEdited<Model>(fromStore(models), fill)
const { changes: unsaved, reset: markSaved } = useDirty(() => ({ ...draft.value, newPrice: JSON.stringify(priceDraft.value) }))

watch(
  () => props.open,
  (open) => {
    if (!open) return
    start(props.model)
    asking.value = null
    replacing.value = false
    if (props.model) void loadImpact()
  },
  { immediate: true },
)

function fill(m: Model | null): void {
  clear()
  draft.value = toModelDraft(m, props.providers[0]?.id)
  priceDraft.value = emptyPriceDraft()
  priceErrors.value = {}
  markSaved()
}

const sharedName = ref<SharedNameProblem | null>(null)

/**
 * `impactSeen`: the user saw what the change affects. `sharedName`: they accepted that another provider has the name; then
 * an error is the dialog's to show.
 */
async function submit(confirmed: { impactSeen?: boolean; sharedName?: boolean } = {}): Promise<void> {
  if (busy.value) return
  const ok = validate(modelErrors(draft.value, servedBy.value))
  const withPrice = !props.model && !isPriceDraftEmpty(priceDraft.value)
  priceErrors.value = withPrice ? validatePrice(priceDraft.value) : {}
  if (!ok || Object.keys(priceErrors.value).length > 0) return
  busy.value = true
  const renamed = draft.value.name.trim() !== edited.value?.name
  try {
    const change: ImpactChange | null = !edited.value ? null
      : edited.value.isEnabled && !draft.value.isEnabled ? 'disable'
      : draft.value.name.trim().toLowerCase() !== edited.value.name.toLowerCase() ? 'rename' : null
    if (change && !confirmed.impactSeen) {
      const found = await loadImpact()
      if (!found || hasImpact(found)) {
        asking.value = change
        return
      }
    }
    const body = { ...fromModelDraft(draft.value, servedBy.value), ...(confirmed.sharedName ? { confirmSharedName: true } : {}) }
    if (edited.value) await models.update(edited.value.id, { ...body, version: edited.value.version })
    else await models.create({ ...body, providerId: draft.value.providerId, ...(withPrice ? { price: toNewPrice(priceDraft.value) } : {}) })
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
      <SelectField v-if="!model" id="model-provider" v-model="draft.providerId" label="Provider" :options="providerOptions" placeholder="Choose a provider" :error="errors.providerId" />
      <TextField id="model-name" v-model="draft.name" label="Name" mono :error="errors.name" hint="The name clients can request directly." />
      <TextField id="model-upstream" v-model="draft.upstreamModel" label="Upstream model" mono :error="errors.upstreamModel" :hint="upstreamHint" />
      <TextField
        v-if="hasBaseModel"
        id="model-base"
        v-model="draft.baseModel"
        label="Base model"
        mono
        :hint="bedrock
          ? 'The model behind the ARN, e.g. anthropic.claude-opus-5-5. Decides which of Bedrock’s APIs is called, and finds the model’s details and price. Filled by Discover models.'
          : 'The model behind the deployment, e.g. gpt-4.1 or claude-sonnet-4-5, when the deployment has a name of its own. Finds its details and price; a Claude model is sent to the resource’s Anthropic API. Filled by Discover models.'"
      />
      <SelectField id="model-kind" v-model="draft.kind" label="Kind" :options="kindOptions" :error="errors.kind" />
      <SelectField id="model-residency" v-model="draft.residency" label="Residency" :options="residencyOptions" :error="errors.residency" :hint="residencyHint" />
      <TextField
        v-if="foundry"
        id="model-publisher"
        v-model="draft.publisher"
        label="Publisher"
        :error="errors.publisher"
        hint="Who publishes the model behind the deployment, e.g. Cohere. A reranker is called at …/providers/<publisher>/v2. Filled by Discover models."
      />
      <template v-if="foundryRerank">
        <TextField id="model-request-url" v-model="draft.requestBaseUrl" label="Request address" mono :error="errors.requestBaseUrl" :hint="requestAddressHint" />
        <SelectField
          id="model-request-auth"
          v-model="draft.requestAuthMode"
          label="Request authentication"
          :options="authOptions"
          :error="errors.requestAuthMode"
          hint="How the provider’s key is sent to the reranker."
        />
        <InlineError v-if="missingAddress" message="This reranker has no request address, so it is not routed. Enter its publisher or a request address." />
      </template>
      <SelectField id="model-profile" v-model="draft.parameterProfile" label="Parameter profile" :options="profileOptions" :error="errors.parameterProfile" />
      <TextAreaField id="model-description" v-model="draft.description" label="Description" :rows="2" hint="Optional. Shown in the catalogue. Filled from the provider's list when empty." />
      <div class="grid grid-cols-2 gap-4 max-md:grid-cols-1">
        <TextField id="model-context" v-model="draft.contextWindow" short label="Context window (tokens)" type="number" min="1" inputmode="numeric" hint="Optional." :error="errors.contextWindow" />
        <TextField
          id="model-max-output"
          v-model="draft.maxOutputTokens"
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
          <ToggleChip v-for="f in featureOptions" :key="f" :label="featureLabel(f)" :model-value="draft.features.includes(f)" @update:model-value="toggleFeature(f, $event)" />
        </div>
      </FieldGroup>
      <TextField id="model-retires-on" v-model="draft.retiresOn" type="date" short label="Retirement date" :error="errors.retiresOn" :hint="retiresOnHint" />
      <CheckField v-model="draft.isEnabled" label="Enabled" description="Turn off to stop routing to this model." />
      <p v-if="unpriced" class="m-0 -mt-2 text-small text-warn" role="status">{{ NO_PRICE }}</p>
      <CheckField
        v-model="draft.autoUpdatePrice"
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

    <ModelPrices v-if="model" :model="model" />

    <template #help="{ labels }"><FormHelp path="pages/providers-models.md" :anchor="model ? 'what-is-on-it' : 'add-a-model-by-hand'" :labels="labels" /></template>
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
    <ReplaceModelDialog v-if="model" v-model:open="replacing" :model="model" @replaced="replaced" />
    <ImpactDialog
      v-if="model" :open="asking !== null" :change="asking ?? 'disable'" of="model" :name="model.publicName" :impact="impact" :error="impactError"
      :action="asking === 'delete' ? remove : () => submit({ impactSeen: true })" @update:open="asking = null"
    />
  </UiDrawer>
</template>
