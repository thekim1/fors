<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue'
import { api } from '@/api'
import type { DiscoveredModel, Provider, SharedNameProblem, UnlistedModel } from '@/api/types'
import { useModelsStore } from '@/stores/models'
import { problemMessage, sharedNameProblem } from '@/utils/problem'
import AppIcon from '../ui/AppIcon.vue'
import InlineError from '../ui/InlineError.vue'
import SelectField from '../ui/SelectField.vue'
import UiButton from '../ui/UiButton.vue'
import UiDialog from '../ui/UiDialog.vue'
import AddedModels from './AddedModels.vue'
import DiscoveredModelsList from './DiscoveredModelsList.vue'
import SharedNameDialog from './SharedNameDialog.vue'
import UnlistedModelsList from './UnlistedModelsList.vue'
import { noFilters } from './discoveredModels'
import { useDiscoveredModels } from './useDiscoveredModels'

const props = defineProps<{
  open: boolean
  /** The provider to list; without one the dialog asks, among `providers`. */
  provider?: Provider | null
  providers?: Provider[]
}>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void }>()

const chosenId = ref('')
/** Azure OpenAI cannot list its deployments. */
const listable = computed(() => (props.providers ?? []).filter((p) => p.type !== 'AzureOpenAI'))
const target = computed(() => props.provider ?? listable.value.find((p) => p.id === chosenId.value) ?? null)
const models = useModelsStore()
const list = useDiscoveredModels(target)
const filters = ref(noFilters())
const loading = ref(false)
const adding = ref(false)
const updating = ref(false)
const error = ref<unknown>(null)
/** Models of this provider it no longer lists (docs/model-availability.md); discovery records them. */
const unlisted = ref<UnlistedModel[]>([])
const addedCount = ref<number | null>(null)
const updatedCount = ref<number | null>(null)
/** The models added since the list was fetched, for the steps after adding. */
const addedIds = ref<string[]>([])
const step = ref<'choose' | 'added'>('choose')
/** Chosen models whose name another provider has; the user confirms them together. */
const shared = ref<{ model: DiscoveredModel; problem: SharedNameProblem }[]>([])
const sharedOpen = ref(false)
const startsOff = computed(() => list.chosen.filter((m) => !list.startsOn(m)).length)

/** Counts the listings, so that an answer for a provider the admin has left is dropped. */
let listing = 0

function reset(): void {
  listing += 1
  list.reset()
  loading.value = false
  error.value = null
  unlisted.value = []
  addedCount.value = null
  updatedCount.value = null
  addedIds.value = []
  step.value = 'choose'
  shared.value = []
}

async function discover(): Promise<void> {
  reset()
  if (!target.value) return
  const mine = listing
  loading.value = true
  try {
    // Needed to match discovered models with the ones already added, including their saved price and tags.
    // After discovery, which also records what the provider says about the saved models (listed, retirement date).
    const result = await api.providers.discoverModels(target.value.id)
    await models.load()
    if (mine !== listing) return
    list.found = result.models
    unlisted.value = result.unlisted
  } catch (e) {
    if (mine === listing) error.value = e
  } finally {
    if (mine === listing) loading.value = false
  }
}

/** After an action on an unlisted model: its new state, without listing the provider again. */
async function reloadUnlisted(): Promise<void> {
  if (!target.value) return
  const id = target.value.id
  unlisted.value = (await api.models.unlisted()).filter((m) => m.providerId === id)
}

watch(
  () => props.open,
  (open) => {
    if (open) {
      filters.value = noFilters()
      chosenId.value = listable.value.length === 1 ? listable.value[0]!.id : ''
      void discover()
    }
  },
)

function choose(id: string): void {
  chosenId.value = id
  void discover()
}

async function updateFromProvider(chosen: DiscoveredModel[]): Promise<void> {
  updating.value = true
  updatedCount.value = null
  let count = 0
  try {
    for (const m of chosen) if (await list.updateFromProvider(m)) count++
  } catch (e) {
    error.value = e
  } finally {
    updating.value = false
    updatedCount.value = count
  }
}

/** Adds one model as chosen in the list. */
async function add(m: DiscoveredModel, confirmSharedName: boolean): Promise<void> {
  const created = await list.add(m, confirmSharedName)
  addedCount.value = (addedCount.value ?? 0) + 1
  addedIds.value.push(created.id)
}

async function addSelected(): Promise<void> {
  if (!target.value || !list.found) return
  const chosen = list.chosen
  // All are checked, so every wrong price is marked.
  const bad = chosen.filter((m) => list.enteredPrice(m) === undefined)[0]
  if (bad) {
    list.editing = bad.id
    return
  }
  adding.value = true
  error.value = null
  addedCount.value = 0
  addedIds.value = []
  shared.value = []
  try {
    for (const m of chosen) {
      try {
        await add(m, false)
      } catch (e) {
        const problem = sharedNameProblem(e)
        if (!problem) throw e
        shared.value.push({ model: m, problem })
      }
    }
  } catch (e) {
    error.value = e
  } finally {
    adding.value = false
    sharedOpen.value = shared.value.length > 0 && !error.value
    await models.load()
    showAdded()
  }
}

/** The user accepted the shared names. Models added before an error stay added, and the dialog keeps the rest. */
async function addShared(): Promise<void> {
  const left = [...shared.value]
  try {
    while (left.length) {
      await add(left[0]!.model, true)
      left.shift()
    }
  } finally {
    await models.load()
    shared.value = left
    showAdded()
  }
}

const stepHeading = ref<HTMLElement | null>(null)
/** The steps after adding: price, route, switch on. After an error the list stays, with what is left to add. */
function showAdded(): void {
  if (addedIds.value.length === 0 || error.value) return
  step.value = 'added'
  if (!sharedOpen.value) void nextTick(() => stepHeading.value?.focus())
}
/** Names another provider has that the admin did not accept: said, so that no chosen model is lost silently. */
const notAdded = computed(() => (sharedOpen.value ? [] : shared.value.map((s) => s.model.id)))
</script>

<template>
  <UiDialog
    wide
    fill
    :open="open"
    title="Discover models"
    :description="target ? `Models offered by ${target.name}. Listing them also tests the connection.` : 'Choose the provider whose models you want to see.'"
    @update:open="emit('update:open', $event)"
  >
    <SelectField
      v-if="!provider && step === 'choose'"
      id="discover-provider"
      :model-value="chosenId"
      label="Provider"
      :options="[{ value: '', label: 'Choose a provider' }, ...listable.map((p) => ({ value: p.id, label: p.name }))]"
      @update:model-value="choose"
    />
    <div v-if="loading" class="text-fg-2" role="status">Contacting provider…</div>
    <InlineError v-if="error" :message="problemMessage(error)" />
    <p v-if="addedCount" class="text-ok" role="status">Added {{ addedCount }} {{ addedCount === 1 ? 'model' : 'models' }}.</p>
    <p v-if="notAdded.length" class="m-0 text-small text-fg-2">Not added, because another provider has the name: {{ notAdded.join(', ') }}.</p>
    <p v-if="updatedCount !== null" class="text-ok" role="status">Updated {{ updatedCount }} {{ updatedCount === 1 ? 'model' : 'models' }} with capabilities from the provider.</p>

    <section v-if="step === 'added'" aria-labelledby="added-h" class="flex flex-col gap-3">
      <h3 id="added-h" ref="stepHeading" tabindex="-1" class="text-heading outline-none">What’s next</h3>
      <AddedModels :ids="addedIds" />
    </section>
    <template v-else-if="list.found">
      <p class="flex items-center gap-2 text-ok"><AppIcon name="check_circle" />Connection works. {{ list.found.length }} models found.</p>
      <section v-if="unlisted.length" aria-labelledby="unlisted-h" class="flex flex-col gap-2">
        <h3 id="unlisted-h" class="text-heading">No longer offered</h3>
        <p class="m-0 text-small text-fg-2">
          {{ target?.name }} no longer lists {{ unlisted.length === 1 ? 'this model' : 'these models' }}. Requests to a model that is gone fail at the provider,
          and a route tries its next target first. Disable or replace {{ unlisted.length === 1 ? 'it' : 'them' }}, or keep {{ unlisted.length === 1 ? 'it' : 'them' }}
          as {{ unlisted.length === 1 ? 'it is' : 'they are' }} if the provider still serves {{ unlisted.length === 1 ? 'it' : 'them' }}.
        </p>
        <UnlistedModelsList :items="unlisted" @changed="reloadUnlisted" />
      </section>
      <p v-if="list.found.length" class="text-small text-fg-3">
        Context size, capabilities and prices are only filled in when they are known. Use Edit to correct capabilities and set prices before you route traffic.
        <template v-if="target?.type === 'AzureAIFoundry'">
          Azure AI Foundry prices are suggested from Azure's public list prices for the deployment's model and type (Global, Data Zone or Regional); check them against your agreement, and Claude, provisioned and batch deployments are left without a price.
          The deployment type also suggests where a Foundry deployment processes data (Global: External, Data Zone: the resource’s zone, Regional: the provider’s); confirm or change it in the model before you route traffic.
        </template>
        <template v-else-if="target?.type === 'AmazonBedrock'">
          A name that starts with eu. is an inference profile that stays within the EU, and one that starts with global. may run in any region: it is added as External. Whether your AWS account may use a model shows at the first request.
        </template>
        <template v-else-if="target?.type === 'VertexAI'">
          This is Google’s whole catalogue of Gemini and Claude, not what your project has turned on or what this location serves. Turn on Claude in Google Cloud’s Model Garden first. Add open models by hand, for example openai/gpt-oss-120b-maas.
        </template>
      </p>
      <DiscoveredModelsList v-if="list.found.length" v-model:filters="filters" :list="list" :updating="updating" @update="updateFromProvider" />
    </template>

    <SharedNameDialog v-model:open="sharedOpen" :problems="shared.map((s) => s.problem)" :action="addShared" />

    <template v-if="step === 'added'" #actions>
      <UiButton @click="step = 'choose'">Add more models</UiButton>
      <UiButton variant="primary" @click="emit('update:open', false)">Done</UiButton>
    </template>
    <template v-else #actions>
      <p v-if="startsOff" class="m-0 mr-auto self-center text-small text-fg-2 max-md:!h-auto" role="status">{{ startsOff }} of {{ list.chosen.length }} will be added switched off.</p>
      <UiButton @click="emit('update:open', false)">Close</UiButton>
      <UiButton v-if="error && !list.found" @click="discover">Try again</UiButton>
      <UiButton v-if="list.found?.length" variant="primary" :loading="adding" :disabled="list.selected.size === 0" @click="addSelected">
        Add {{ list.selected.size || '' }} selected
      </UiButton>
    </template>
  </UiDialog>
</template>
