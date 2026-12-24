<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue'
import { api } from '@/api'
import { useDirty } from '@/composables/useDirty'
import type { DataResidency, Provider, ProviderAuthMode, ProviderCapability, ProviderType } from '@/api/types'
import { DATA_RESIDENCIES, PROVIDER_AUTH_MODES, PROVIDER_CAPABILITIES, PROVIDER_TYPES } from '@/api/types'
import { fromStore, useEdited } from '@/composables/useEdited'
import { useFormErrors } from '@/composables/useFormErrors'
import { useLatest } from '@/composables/useLatest'
import { useModelsStore } from '@/stores/models'
import { useProvidersStore } from '@/stores/providers'
import { useUiStore } from '@/stores/ui'
import { AUTH_MODE_LABEL, CAPABILITY_LABEL, MENU, PROVIDER_TYPE_LABEL, RESIDENCY, TYPE_CAPABILITIES, plural } from '@/utils/labels'
import { formatDateTime } from '@/utils/format'
import { problemMessage } from '@/utils/problem'
import { toggled } from '@/utils/toggled'
import CheckField from '../ui/CheckField.vue'
import FormError from '../shared/FormError.vue'
import FieldGroup from '../ui/FieldGroup.vue'
import InlineError from '../ui/InlineError.vue'
import MenuButton from '../ui/MenuButton.vue'
import SelectField from '../ui/SelectField.vue'
import TextField from '../ui/TextField.vue'
import ToggleChip from '../ui/ToggleChip.vue'
import UiBadge from '../ui/UiBadge.vue'
import UiButton from '../ui/UiButton.vue'
import UiDrawer from '../ui/UiDrawer.vue'
import DiscoverModelsDialog from './DiscoverModelsDialog.vue'
import ImpactDialog from './ImpactDialog.vue'
import { hasImpact, type ImpactChange } from './impact'

const discoverOpen = ref(false)
const props = defineProps<{ open: boolean; provider: Provider | null }>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void; (e: 'deleted'): void }>()

const providers = useProvidersStore()
// Discovery records the models the provider no longer lists and when it was checked: show that once the dialog closes.
watch(discoverOpen, (open) => {
  if (!open) void providers.load()
})
const models = useModelsStore()
const ui = useUiStore()
const { errors, formError, changed, clear, validate, applyServerError } = useFormErrors({
  name: 'prov-name',
  displayName: 'prov-display',
  type: 'prov-type',
  baseUrl: 'prov-url',
  authMode: 'prov-auth',
  credential: 'prov-credential',
  residency: 'prov-residency',
  capabilities: 'prov-capabilities',
  timeoutSeconds: 'prov-timeout',
})

const name = ref('')
const displayName = ref('')
const type = ref<ProviderType>('OpenAICompatible')
const baseUrl = ref('')
const authMode = ref<ProviderAuthMode>('None')
const credential = ref('')
const clearCredential = ref(false)
const residency = ref<DataResidency>('OnPrem')
const DEFAULT_ENDPOINTS: ProviderCapability[] = ['ChatCompletions', 'Streaming', 'Embeddings']
const capabilities = ref<ProviderCapability[]>([...DEFAULT_ENDPOINTS])
const selectableCapabilities = PROVIDER_CAPABILITIES
/** Only an OpenAI-compatible server has endpoints to choose; other types serve what their API offers. */
const chooseEndpoints = computed(() => TYPE_CAPABILITIES[type.value] === null)
const typeSupports = computed(() =>
  (TYPE_CAPABILITIES[type.value] ?? [])
    .filter((c) => c !== 'Streaming')
    .map((c) => CAPABILITY_LABEL[c])
    .join(', '),
)
const timeoutSeconds = ref('120')
const isEnabled = ref(true)
const autoUpdatePrices = ref(true)
const riksbankExchangeRate = ref(false)
const disableUnlistedModels = ref(false)
const baseUrlHint = computed(() =>
  type.value === 'AzureAIFoundry'
    ? 'Paste the project endpoint from the Foundry portal (…services.ai.azure.com/api/projects/<project>). Discover models lists that project’s deployments, Claude included; requests go to the resource’s …/openai/v1, and Claude’s to …/anthropic/v1.'
    : type.value === 'Gdm'
      ? 'GDM AI: use https://ai.gdm.se/api/v1 with a Bearer token. Discover models reads the model types from GDM’s public catalogue; its SEK list prices are converted at Admin:GdmSekPerUsd, or at Riksbanken’s daily rate when you choose that below.'
      : undefined,
)
const busy = ref(false)
const drainBusy = ref(false)
const drainError = ref<unknown>(null)

const typeOptions = PROVIDER_TYPES.map((v) => ({ value: v, label: PROVIDER_TYPE_LABEL[v] }))
const authOptions = PROVIDER_AUTH_MODES.map((v) => ({ value: v, label: AUTH_MODE_LABEL[v] }))
const residencyOptions = DATA_RESIDENCIES.map((v) => ({ value: v, label: `${RESIDENCY[v].glyph} ${RESIDENCY[v].label}` }))
const modelCount = computed(() => props.provider?.deploymentCount ?? 0)
const { edited, start, loadNew } = useEdited<Provider>(fromStore(providers), fill)
/** Discovery uses the saved provider, so unsaved edits (a new URL or key) are saved first. */
const dirty = computed(() => {
  const p = edited.value
  if (!p) return false
  return (
    name.value.trim() !== p.name ||
    (displayName.value.trim() || null) !== (p.displayName ?? null) ||
    type.value !== p.type ||
    baseUrl.value.trim() !== p.baseUrl ||
    authMode.value !== p.authMode ||
    credential.value !== '' ||
    clearCredential.value ||
    residency.value !== p.residency ||
    (chooseEndpoints.value && [...capabilities.value].sort().join() !== [...p.capabilities].sort().join()) ||
    Number(timeoutSeconds.value) !== p.timeoutSeconds ||
    isEnabled.value !== p.isEnabled ||
    autoUpdatePrices.value !== p.autoUpdatePrices ||
    (type.value === 'Gdm' && riksbankExchangeRate.value !== (p.riksbankExchangeRate ?? false)) ||
    disableUnlistedModels.value !== (p.disableUnlistedModels ?? false)
  )
})

/** What uses the provider's models, read before a change that can break something; the dialog opens when it is known. */
const { data: impact, error: impactError, load: loadImpact } = useLatest(() => api.providers.impact(props.provider!.id))
const asking = ref<ImpactChange | null>(null)
let discoverAfter = false
async function ask(change: ImpactChange): Promise<void> {
  await loadImpact()
  asking.value = change
}

// Closing with unsaved changes asks first (UiDrawer's `unsaved`); the form's saved state is what it opened with.
const { changes: unsaved, reset: markSaved } = useDirty(() => ({
  name: name.value, displayName: displayName.value, type: type.value, baseUrl: baseUrl.value, authMode: authMode.value,
  credential: credential.value, clearCredential: clearCredential.value, residency: residency.value, capabilities: capabilities.value,
  timeoutSeconds: timeoutSeconds.value, isEnabled: isEnabled.value, autoUpdatePrices: autoUpdatePrices.value,
  riksbankExchangeRate: riksbankExchangeRate.value, disableUnlistedModels: disableUnlistedModels.value,
}))

watch(
  () => props.open,
  (open) => {
    if (!open) return
    start(props.provider)
    drainError.value = null
    asking.value = null
  },
  { immediate: true },
)

function fill(p: Provider | null): void {
  clear()
  name.value = p?.name ?? ''
  displayName.value = p?.displayName ?? ''
  type.value = p?.type ?? 'OpenAICompatible'
  baseUrl.value = p?.baseUrl ?? ''
  authMode.value = p?.authMode ?? 'None'
  credential.value = ''
  clearCredential.value = false
  residency.value = p?.residency ?? 'OnPrem'
  capabilities.value = p ? [...p.capabilities] : [...DEFAULT_ENDPOINTS]
  timeoutSeconds.value = String(p?.timeoutSeconds ?? 120)
  isEnabled.value = p?.isEnabled ?? true
  autoUpdatePrices.value = p?.autoUpdatePrices ?? true
  riksbankExchangeRate.value = p?.riksbankExchangeRate ?? false
  disableUnlistedModels.value = p?.disableUnlistedModels ?? false
  void nextTick(markSaved)
}

function toggleCapability(capability: ProviderCapability, on: boolean): void {
  capabilities.value = toggled(capabilities.value, capability, on)
}

function urlProblem(): string | false {
  if (!baseUrl.value.trim()) return 'Enter the base URL of the provider.'
  try {
    const url = new URL(baseUrl.value.trim())
    return url.protocol === 'http:' || url.protocol === 'https:' ? false : 'The base URL must start with http:// or https://.'
  } catch {
    return 'Enter a full URL, for example https://api.example.com/v1.'
  }
}

function origin(url: string): string | null {
  try {
    return new URL(url.trim()).origin
  } catch {
    return null
  }
}

// The server refuses to keep a stored credential when the address moves to another scheme, host or port.
function credentialProblem(): string | false {
  const p = edited.value
  if (!p?.hasCredential || clearCredential.value || credential.value || origin(baseUrl.value) === origin(p.baseUrl)) return false
  return "Enter the credential again when you change the provider's address. The stored credential is never sent to a new address."
}

function timeoutProblem(): string | false {
  const value = Number(timeoutSeconds.value)
  return timeoutSeconds.value.trim() !== '' && Number.isFinite(value) && value >= 1 && value <= 900 ? false : 'Enter a timeout between 1 and 900 seconds.'
}

const renamed = computed(() => !!edited.value && name.value.trim() !== '' && name.value.trim().toLowerCase() !== edited.value.name.toLowerCase())
const renameNote = computed(
  () => `Routing rules and keys follow to the new name when you save. Clients that call ${edited.value?.name}/<model> must change to ${name.value.trim()}/<model>.`,
)

const askAction = (): Promise<void> => (asking.value === 'delete' ? remove() : asking.value === 'drain' ? drain() : submit(discoverAfter, true))

/** `impactSeen`: the user saw what disabling or renaming the provider affects. */
async function submit(thenDiscover = false, impactSeen = false): Promise<void> {
  if (busy.value) return
  const ok = validate({
    name: !name.value.trim() && 'Give the provider a name.',
    baseUrl: urlProblem(),
    credential: credentialProblem(),
    timeoutSeconds: timeoutProblem(),
  })
  if (!ok) return
  busy.value = true
  const reloadModels = renamed.value && models.loaded // their providerName and publicName change
  try {
    const change: ImpactChange | null = !edited.value ? null : edited.value.isEnabled && !isEnabled.value ? 'disable' : renamed.value ? 'rename' : null
    if (change && !impactSeen) {
      const found = await loadImpact()
      if (!found || hasImpact(found)) {
        discoverAfter = thenDiscover
        asking.value = change
        return
      }
    }
    const body = {
      name: name.value.trim(),
      displayName: displayName.value.trim() || null,
      type: type.value,
      baseUrl: baseUrl.value.trim(),
      authMode: authMode.value,
      residency: residency.value,
      ...(chooseEndpoints.value ? { capabilities: capabilities.value } : {}),
      timeoutSeconds: Number(timeoutSeconds.value),
      isEnabled: isEnabled.value,
      autoUpdatePrices: autoUpdatePrices.value,
      ...(type.value === 'Gdm' ? { riksbankExchangeRate: riksbankExchangeRate.value } : {}),
      disableUnlistedModels: disableUnlistedModels.value,
      ...(clearCredential.value ? { credential: '' } : credential.value ? { credential: credential.value } : {}),
    }
    const saved = edited.value ? await providers.update(edited.value.id, { ...body, version: edited.value.version }) : await providers.create(body)
    if (reloadModels) await models.load()
    ui.notify('Provider saved')
    if (thenDiscover) {
      start(saved) // the server may rewrite the URL (a Foundry project endpoint becomes …/openai/v1)
      discoverOpen.value = true
    } else {
      emit('update:open', false)
    }
  } catch (e) {
    applyServerError(e)
  } finally {
    busy.value = false
  }
}

/** From the dialog, which shows the error. */
async function drain(): Promise<void> {
  await providers.setDrained(props.provider!.id, true)
  ui.notify('Provider drained')
}

async function resume(): Promise<void> {
  if (!props.provider) return
  drainBusy.value = true
  drainError.value = null
  try {
    await providers.setDrained(props.provider.id, false)
    ui.notify('Provider resumed')
  } catch (e) {
    drainError.value = e
  } finally {
    drainBusy.value = false
  }
}

async function remove(): Promise<void> {
  if (!props.provider) return
  const withModels = modelCount.value > 0
  await providers.remove(props.provider.id, withModels)
  // Other providers' models may lose their provider/ prefix (publicName), so reload rather than filter.
  if (withModels && models.loaded) await models.load()
  ui.notify(withModels ? `Provider and ${plural(modelCount.value, 'model')} deleted` : 'Provider deleted')
  emit('deleted')
  emit('update:open', false)
}
</script>

<template>
  <UiDrawer :unsaved="unsaved" wide :open="open" :title="provider ? 'Edit provider' : 'New provider'" mono :subtitle="provider?.name" @update:open="emit('update:open', $event)">
    <template v-if="provider" #badge>
      <span class="flex flex-wrap gap-1.5">
        <UiBadge :tone="provider.isEnabled ? 'ok' : 'neutral'" :label="provider.isEnabled ? 'Enabled' : 'Disabled'" />
        <UiBadge v-if="provider.isDrained" tone="neutral" label="Drained" />
      </span>
    </template>
    <form id="provider-form" class="flex flex-col gap-5" novalidate @submit.prevent="submit()">
      <FormError :message="formError" :changed="changed" :load="loadNew" />
      <TextField id="prov-name" v-model="name" label="Name" mono :error="errors.name" hint="Shown in routes and reports." />
      <InlineError v-if="renamed" tone="warn" title="Clients may need a change" :message="renameNote" data-test="rename-note" />
      <TextField id="prov-display" v-model="displayName" label="Display name" hint="Optional." :error="errors.displayName" />
      <SelectField id="prov-type" v-model="type" label="Type" :options="typeOptions" :error="errors.type" />
      <TextField id="prov-url" v-model="baseUrl" label="Base URL" type="url" inputmode="url" mono :error="errors.baseUrl" :hint="baseUrlHint" />
      <SelectField id="prov-auth" v-model="authMode" label="Authentication" :options="authOptions" :error="errors.authMode" />
      <div class="flex flex-col gap-2">
        <TextField
          id="prov-credential"
          v-model="credential"
          label="Credential"
          type="password"
          autocomplete="new-password"
          :disabled="clearCredential"
          :error="errors.credential"
          :hint="provider?.hasCredential ? 'A credential is stored. Leave empty to keep it. It is never shown again.' : 'Write-only. It is never shown again.'"
        />
        <CheckField v-if="provider?.hasCredential" v-model="clearCredential" label="Remove stored credential" />
      </div>
      <SelectField id="prov-residency" v-model="residency" label="Residency" :options="residencyOptions" :error="errors.residency" :hint="RESIDENCY[residency].description" />
      <p v-if="!chooseEndpoints" class="m-0 text-small text-fg-2">
        Supports {{ typeSupports }}, with streaming. Which models get which requests follows from each model’s kind.
      </p>
      <FieldGroup
        v-else
        legend="Endpoints this server offers"
        hint="Depends on the software behind it (vLLM, LiteLLM, a speech server). Which models get which requests follows from each model’s kind."
      >
        <div id="prov-capabilities" class="flex flex-wrap gap-2">
          <ToggleChip
            v-for="c in selectableCapabilities"
            :key="c"
            :label="CAPABILITY_LABEL[c]"
            :model-value="capabilities.includes(c)"
            @update:model-value="toggleCapability(c, $event)"
          />
        </div>
      </FieldGroup>
      <TextField id="prov-timeout" v-model="timeoutSeconds" short label="Timeout (seconds)" type="number" min="1" max="900" inputmode="numeric" :error="errors.timeoutSeconds" />
      <CheckField v-model="isEnabled" label="Enabled" description="Turn off to stop routing to this provider." />
      <CheckField
        v-model="autoUpdatePrices"
        label="Prices from the provider's list"
        description="Models follow the provider's list price, updated daily, unless a model opts out (Anthropic, Ollama Cloud, OpenAI, OpenRouter, Claude on Azure, and GDM when a SEK/USD rate is chosen). Other Azure deployments keep their own price and get the models.dev price only while they have none. Turn off to set every price yourself."
      />
      <CheckField
        v-if="type === 'Gdm'"
        v-model="riksbankExchangeRate"
        label="Convert SEK prices at Riksbanken's daily rate"
        description="GDM's list prices are in SEK. On, they are converted at Riksbanken's latest SEK/USD rate, and a model's price changes when the rate has moved 2% or more. Off, they use the fixed Admin:GdmSekPerUsd, or stay manual without it. The rate is your organisation's accounting choice."
      />
      <CheckField
        v-if="type !== 'AzureOpenAI'"
        v-model="disableUnlistedModels"
        label="Disable models the provider no longer offers"
        description="The nightly check disables a model the provider stopped listing, unless a route or routing rule would be left without a working target. Off, the model is only flagged and you decide. Whether models may be switched off without a person deciding is your organisation's choice."
      />
    </form>

    <section v-if="provider" class="mt-8 flex flex-col gap-3 border-t border-border pt-6" aria-labelledby="prov-discover">
      <h3 id="prov-discover" class="text-heading">Models</h3>
      <p class="text-fg-2">Fetch the models this provider offers and add them in one go. This also tests the connection with the saved URL and credential.</p>
      <p v-if="provider.modelsCheckError" class="text-small text-warn">The last check of the model list failed: {{ provider.modelsCheckError }}</p>
      <p v-else-if="provider.modelsCheckedAt" class="text-small text-fg-3">Model list last checked {{ formatDateTime(provider.modelsCheckedAt) }}.</p>
      <p v-if="provider.unlistedCount" class="text-small text-warn">
        {{ plural(provider.unlistedCount, 'model') }} of this provider {{ provider.unlistedCount === 1 ? 'is' : 'are' }} no longer offered. Discover models shows {{ provider.unlistedCount === 1 ? 'it' : 'them' }}.
      </p>
      <p v-if="dirty" id="prov-discover-unsaved" class="text-small text-fg-2">You have unsaved changes; they are saved before the models are fetched.</p>
      <div>
        <UiButton icon="search" :loading="busy" :aria-describedby="dirty ? 'prov-discover-unsaved' : undefined" @click="dirty ? submit(true) : (discoverOpen = true)">
          {{ dirty ? 'Save and discover models' : 'Discover models' }}
        </UiButton>
      </div>
    </section>

    <section v-if="provider" class="mt-8 flex flex-col gap-3 border-t border-border pt-6" aria-labelledby="prov-traffic">
      <h3 id="prov-traffic" class="text-heading">Traffic</h3>
      <p class="text-fg-2">
        {{ provider.isDrained ? 'This provider is drained. Routes skip it.' : 'This provider receives requests from the routes that use it.' }}
      </p>
      <InlineError v-if="drainError" :message="problemMessage(drainError)" />
      <div>
        <UiButton v-if="provider.isDrained" icon="play_arrow" :loading="drainBusy" @click="resume">Resume traffic</UiButton>
        <UiButton v-else icon="pause" @click="ask('drain')">Drain provider</UiButton>
      </div>
    </section>

    <template #footer="{ close }">
      <UiButton variant="primary" type="submit" form="provider-form" :loading="busy">{{ provider ? 'Save changes' : 'Create provider' }}</UiButton>
      <UiButton @click="close">Cancel</UiButton>
      <!-- Layout rule 1: deleting is on the ⋯ menu, last and red, behind its confirmation. -->
      <MenuButton
        v-if="provider" class="ml-auto" :label="MENU.more(provider.name)"
        :items="[{ key: 'delete', label: 'Delete provider…', icon: 'delete', danger: true }]" @select="ask('delete')"
      />
    </template>

    <DiscoverModelsDialog v-model:open="discoverOpen" :provider="provider" />
    <ImpactDialog
      v-if="provider" :open="asking !== null" :change="asking ?? 'disable'" of="provider" :name="provider.displayName ?? provider.name" :impact="impact" :error="impactError"
      :confirm-label="asking === 'delete' && modelCount ? `Delete provider and ${plural(modelCount, 'model')}` : undefined"
      :detail="asking === 'delete' && modelCount ? `Its ${plural(modelCount, 'model')} and their prices are removed too.` : undefined"
      :action="askAction" @update:open="asking = null"
    />
  </UiDrawer>
</template>
