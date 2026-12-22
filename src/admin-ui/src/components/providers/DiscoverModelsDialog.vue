<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue'
import { api } from '@/api'
import type { DiscoveredModel, DiscoveredPrice, Model, Provider, SharedNameProblem, UnlistedModel } from '@/api/types'
import { useModelsStore } from '@/stores/models'
import { formatNumber, formatUsd } from '@/utils/format'
import { KIND_LABEL, MODEL_FEATURES, NO_PRICE, RESIDENCY, featureLabel } from '@/utils/labels'
import { problemMessage, sharedNameProblem } from '@/utils/problem'
import { retirement } from '@/utils/retirement'
import AppIcon from '../ui/AppIcon.vue'
import FilterSelect from '../ui/FilterSelect.vue'
import InlineError from '../ui/InlineError.vue'
import SelectField from '../ui/SelectField.vue'
import TextField from '../ui/TextField.vue'
import ToggleChip from '../ui/ToggleChip.vue'
import UiBadge from '../ui/UiBadge.vue'
import SearchField from '../ui/SearchField.vue'
import UiButton from '../ui/UiButton.vue'
import UiDialog from '../ui/UiDialog.vue'
import AddedModels from './AddedModels.vue'
import SharedNameDialog from './SharedNameDialog.vue'
import UnlistedModelsList from './UnlistedModelsList.vue'
import { emptyPriceDraft, isPriceDraftEmpty, toNewPrice, validatePrice, type PriceDraft, type PriceErrors } from './priceDraft'

interface Draft {
  features: string[]
  price: PriceDraft
}

const props = defineProps<{
  open: boolean
  /** The provider to list; without one the dialog asks, among `providers`. */
  provider?: Provider | null
  providers?: Provider[]
}>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void }>()

const ALL = 'all'
const chosenId = ref('')
/** Azure OpenAI cannot list its deployments. */
const listable = computed(() => (props.providers ?? []).filter((p) => p.type !== 'AzureOpenAI'))
const target = computed(() => props.provider ?? listable.value.find((p) => p.id === chosenId.value) ?? null)
const models = useModelsStore()
const loading = ref(false)
const adding = ref(false)
const error = ref<unknown>(null)
const found = ref<DiscoveredModel[] | null>(null)
/** Models of this provider it no longer lists (docs/model-availability.md); discovery records them. */
const unlisted = ref<UnlistedModel[]>([])
const selected = ref<Set<string>>(new Set())
const addedCount = ref<number | null>(null)
/** The models added since the list was fetched, for the steps after adding. */
const addedIds = ref<string[]>([])
const step = ref<'choose' | 'added'>('choose')
/** Whether a model is added switched on, where the admin chose something else than its default. */
const switches = ref<Record<string, boolean>>({})

const filter = ref('')
const kind = ref(ALL)
const feature = ref(ALL)
const state = ref(ALL)
const sort = ref('name')

// Edits made in the list. New models apply them when added; models already added save them on request.
const drafts = ref<Record<string, Draft>>({})
const priceErrors = ref<Record<string, PriceErrors>>({})
/** Chosen models whose name another provider has; the user confirms them together. */
const shared = ref<{ model: DiscoveredModel; problem: SharedNameProblem }[]>([])
const sharedOpen = ref(false)
const editing = ref<string | null>(null)
const saving = ref<string | null>(null)
const savedId = ref<string | null>(null)
const rowError = ref<{ id: string; error: unknown } | null>(null)

const upstreamName = (m: DiscoveredModel): string => m.upstreamModel ?? m.id

const existing = (m: DiscoveredModel): Model | undefined =>
  models.items.find(
    (x) =>
      x.providerId === target.value?.id &&
      x.upstreamModel === upstreamName(m) &&
      // GDM's docling and docling-advanced share an upstream model; their billing base model/name tells them apart.
      (target.value?.type !== 'Gdm' || (x.baseModel ?? null) === (m.baseModel ?? null) || x.name === m.id),
  )

/** Other providers with a model of the same name: clients then name the provider (provider/model); nothing falls back by itself. */
const sharedWith = (m: DiscoveredModel): string[] =>
  !target.value || m.alreadyAdded
    ? []
    : [...new Set(models.items.filter((x) => x.providerId !== target.value!.id && x.name.toLowerCase() === m.id.toLowerCase()).map((x) => x.providerName))]

const priceToDraft = (p: DiscoveredPrice | null | undefined): PriceDraft => ({
  ...emptyPriceDraft(),
  ...(p ? { input: String(p.inputPerMillionUsd), cached: String(p.cachedInputPerMillionUsd), output: String(p.outputPerMillionUsd) } : {}),
  ...(p?.audioInputPerMillionUsd ? { audioIn: String(p.audioInputPerMillionUsd) } : {}),
  ...(p?.audioOutputPerMillionUsd ? { audioOut: String(p.audioOutputPerMillionUsd) } : {}),
  ...(p?.audioPerMinuteUsd ? { audio: String(p.audioPerMinuteUsd), audioUnit: 'minute' as const } : {}),
  ...(p?.perPageUsd ? { page: String(p.perPageUsd) } : {}),
  ...(p?.perImageUsd ? { image: String(p.perImageUsd) } : {}),
  ...(p?.perMegapixelUsd ? { megapixel: String(p.perMegapixelUsd) } : {}),
  ...(p?.cacheWriteInputPerMillionUsd != null ? { cacheWrite: String(p.cacheWriteInputPerMillionUsd) } : {}),
})

/** Audio token prices only apply to speech models; others leave them out of the form. */
const hasAudioTokens = (m: DiscoveredModel): boolean =>
  m.kind === 'Realtime' || m.kind === 'Transcription' || m.kind === 'SpeechTranslation' || !!priceOf(m)?.audioInputPerMillionUsd

/** Duration-priced speech models: recorded transcription, live transcription and text to speech. */
const hasAudioDuration = (m: DiscoveredModel): boolean =>
  m.kind === 'Transcription' || m.kind === 'Realtime' || m.kind === 'SpeechTranslation' || m.kind === 'SpeechSynthesis' ||
  !!priceOf(m)?.audioPerMinuteUsd

const hasPagePrice = (m: DiscoveredModel): boolean => m.kind === 'DocumentConversion' || !!priceOf(m)?.perPageUsd

const hasPicturePrice = (m: DiscoveredModel): boolean => m.kind === 'Image' || !!priceOf(m)?.perImageUsd

const hasMegapixelPrice = (m: DiscoveredModel): boolean => m.kind === 'Image' || !!priceOf(m)?.perMegapixelUsd

/** A suggested price is shown until the model is added with a price of its own. */
const suggestedFrom = (m: DiscoveredModel): string | null => (existing(m)?.currentPrice ? null : m.priceSource)

/** What the provider says; an added model's own date and state count when it has them. */
const retiring = (m: DiscoveredModel) => retirement(existing(m) ?? { retiresOn: m.retiresOn, isEnabled: true })

const featuresOf = (m: DiscoveredModel): string[] => drafts.value[m.id]?.features ?? existing(m)?.features ?? m.features
const priceOf = (m: DiscoveredModel) => existing(m)?.currentPrice ?? m.price
/** The price in the list, unless the admin has changed the one a new model is added with. */
const listedPrice = (m: DiscoveredModel) => {
  const draft = m.alreadyAdded ? undefined : drafts.value[m.id]
  return draft && JSON.stringify(draft.price) !== JSON.stringify(priceToDraft(m.price)) ? null : priceOf(m)
}

/** The price the model is added with: what the admin entered, else what the provider or a price list says. */
const hasPrice = (m: DiscoveredModel): boolean => (drafts.value[m.id] ? !isPriceDraftEmpty(drafts.value[m.id]!.price) : !!m.price)
/** Without a price the cost is not counted, so such a model waits until someone switches it on. */
const startsOn = (m: DiscoveredModel): boolean => switches.value[m.id] ?? hasPrice(m)
const chosen = computed(() => (found.value ?? []).filter((m) => selected.value.has(m.id)))
const startsOff = computed(() => chosen.value.filter((m) => !startsOn(m)).length)

const kindOptions = [{ value: ALL, label: 'All kinds' }, ...Object.entries(KIND_LABEL).map(([value, label]) => ({ value, label }))]
const stateOptions = [
  { value: ALL, label: 'All' },
  { value: 'new', label: 'Not added' },
  { value: 'added', label: 'Already added' },
]
const sortOptions = [
  { value: 'name', label: 'Name' },
  { value: 'context', label: 'Largest context' },
  { value: 'priceAsc', label: 'Lowest price' },
  { value: 'priceDesc', label: 'Highest price' },
]
const featureOptions = computed(() => {
  const present = new Set((found.value ?? []).flatMap((m) => m.features))
  const known = MODEL_FEATURES.filter((f) => present.has(f))
  const other = [...present].filter((f) => !(MODEL_FEATURES as readonly string[]).includes(f)).sort()
  return [{ value: ALL, label: 'Any capability' }, ...[...known, ...other].map((f) => ({ value: f, label: featureLabel(f) }))]
})

const visible = computed(() => {
  const q = filter.value.trim().toLowerCase()
  const list = (found.value ?? []).filter((m) => {
    if (q && !m.id.toLowerCase().includes(q) && !featuresOf(m).some((f) => f.includes(q))) return false
    if (kind.value !== ALL && m.kind !== kind.value) return false
    if (feature.value !== ALL && !featuresOf(m).includes(feature.value)) return false
    if (state.value === 'new' && m.alreadyAdded) return false
    if (state.value === 'added' && !m.alreadyAdded) return false
    return true
  })
  const price = (m: DiscoveredModel) => priceOf(m)?.inputPerMillionUsd
  return list.sort((a, b) => {
    if (sort.value === 'context') return (b.contextWindow ?? -1) - (a.contextWindow ?? -1) || a.id.localeCompare(b.id)
    if (sort.value === 'priceAsc' || sort.value === 'priceDesc') {
      const x = price(a)
      const y = price(b)
      if (x == null || y == null) return x == null && y == null ? a.id.localeCompare(b.id) : x == null ? 1 : -1
      return (sort.value === 'priceAsc' ? x - y : y - x) || a.id.localeCompare(b.id)
    }
    return a.id.localeCompare(b.id, 'sv', { numeric: true })
  })
})
/**
 * What discovery knows that the saved model lacks: capabilities, context window, description, the model behind a deployment
 * and its publisher. A residency is never changed here: the admin decides it in the model.
 */
function pendingUpdate(
  m: DiscoveredModel,
): { features: string[]; context: number | null; description: string | null; baseModel: string | null; publisher: string | null } | null {
  const current = existing(m)
  if (!current) return null
  const features = m.features.filter((f) => !current.features.includes(f))
  const context = current.contextWindow == null ? m.contextWindow : null
  const description = !current.description && m.description ? m.description : null
  const baseModel = !current.baseModel && m.baseModel && m.baseModel !== current.upstreamModel ? m.baseModel : null
  const publisher = !current.publisher && m.publisher ? m.publisher : null
  return features.length || context != null || description || baseModel || publisher ? { features, context, description, baseModel, publisher } : null
}
const updatable = computed(() => visible.value.filter((m) => pendingUpdate(m)))
const updating = ref(false)
const updatedCount = ref<number | null>(null)

/** Adds what the provider and models.dev report to saved models. Tags and text set by hand are kept; nothing is removed. */
async function updateFromProvider(list: DiscoveredModel[]): Promise<void> {
  updating.value = true
  rowError.value = null
  updatedCount.value = null
  let count = 0
  try {
    for (const m of list) {
      const current = existing(m)
      const pending = pendingUpdate(m)
      if (!current || !pending) continue
      const merged = [...new Set([...current.features, ...pending.features])].sort()
      await models.update(current.id, {
        name: current.name,
        upstreamModel: current.upstreamModel,
        kind: current.kind,
        parameterProfile: current.parameterProfile,
        contextWindow: pending.context ?? current.contextWindow,
        maxOutputTokens: current.maxOutputTokens,
        isEnabled: current.isEnabled,
        features: merged,
        ...(pending.description ? { description: pending.description } : {}),
        ...(pending.baseModel ? { baseModel: pending.baseModel } : {}),
        ...(pending.publisher ? { publisher: pending.publisher } : {}),
        // A PUT replaces these: keep what the admin set.
        residency: current.residencyOverride,
        requestAuthMode: current.requestAuthMode,
      })
      const draft = drafts.value[m.id]
      if (draft) draft.features = merged
      count++
    }
  } catch (e) {
    error.value = e
  } finally {
    updating.value = false
    updatedCount.value = count
  }
}

const selectable = computed(() => visible.value.filter((m) => !m.alreadyAdded))
/** An added model whose price follows models.dev: its price is not edited here. */
const followsList = (m: DiscoveredModel): boolean => existing(m)?.priceMode === 'List'

/** Counts the listings, so that an answer for a provider the admin has left is dropped. */
let listing = 0

function reset(): void {
  listing += 1
  loading.value = false
  error.value = null
  found.value = null
  unlisted.value = []
  addedCount.value = null
  updatedCount.value = null
  selected.value = new Set()
  drafts.value = {}
  switches.value = {}
  addedIds.value = []
  step.value = 'choose'
  shared.value = []
  priceErrors.value = {}
  editing.value = null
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
    found.value = result.models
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
      filter.value = ''
      kind.value = feature.value = state.value = ALL
      sort.value = 'name'
      chosenId.value = listable.value.length === 1 ? listable.value[0]!.id : ''
      void discover()
    }
  },
)

function choose(id: string): void {
  chosenId.value = id
  void discover()
}

function toggle(id: string, on: boolean): void {
  const next = new Set(selected.value)
  if (on) next.add(id)
  else next.delete(id)
  selected.value = next
}
function toggleAll(on: boolean): void {
  const next = new Set(selected.value)
  for (const m of selectable.value) {
    if (on) next.add(m.id)
    else next.delete(m.id)
  }
  selected.value = next
}

function draftFor(m: DiscoveredModel): Draft {
  return (drafts.value[m.id] ??= { features: [...featuresOf(m)], price: priceToDraft(priceOf(m)) })
}
/** Read-only view of a draft for rendering; never creates one. */
const peek = (m: DiscoveredModel): Draft => drafts.value[m.id] ?? { features: [...featuresOf(m)], price: priceToDraft(priceOf(m)) }
function toggleEditor(m: DiscoveredModel): void {
  if (editing.value === m.id) {
    editing.value = null
    return
  }
  draftFor(m)
  editing.value = m.id
  savedId.value = null
  rowError.value = null
}
function setFeature(m: DiscoveredModel, f: string, on: boolean): void {
  const d = draftFor(m)
  d.features = on ? [...d.features, f] : d.features.filter((x) => x !== f)
}
function setPrice(m: DiscoveredModel, key: 'input' | 'cached' | 'output' | 'audio' | 'audioIn' | 'audioOut' | 'image' | 'page' | 'megapixel', value: string): void {
  draftFor(m).price[key] = value
}
const featureChoices = (m: DiscoveredModel): string[] => [...new Set([...MODEL_FEATURES, ...m.features, ...peek(m).features])]

/** Returns the price to save, null when none was entered, or undefined when the entered price is invalid. */
function resolvePrice(m: DiscoveredModel): ReturnType<typeof toNewPrice> | null | undefined {
  const d = drafts.value[m.id]
  if (!d || isPriceDraftEmpty(d.price)) return null
  const price = { ...d.price, from: '' }
  // Duration/picture/page/megapixel-only prices have no token prices: store zeroes rather than making the admin fill them.
  if ((price.audio.trim() || price.image.trim() || price.page.trim() || price.megapixel.trim()) && !price.input.trim() && !price.output.trim()) {
    price.input = price.cached = price.output = '0'
  }
  // Many providers charge the same for cached input, so an empty cached price is filled in rather than rejected.
  else if (!price.cached.trim() && price.input.trim()) price.cached = price.input
  const errors = validatePrice(price)
  priceErrors.value = { ...priceErrors.value, [m.id]: errors }
  return Object.keys(errors).length ? undefined : toNewPrice(price)
}

const samePrice = (a: ReturnType<typeof toNewPrice>, b: Model['currentPrice']): boolean =>
  !!b && a.inputPerMillionUsd === b.inputPerMillionUsd && a.cachedInputPerMillionUsd === b.cachedInputPerMillionUsd && a.outputPerMillionUsd === b.outputPerMillionUsd &&
  a.audioInputPerMillionUsd === b.audioInputPerMillionUsd && a.audioOutputPerMillionUsd === b.audioOutputPerMillionUsd &&
  a.audioPerMinuteUsd === b.audioPerMinuteUsd && a.perImageUsd === b.perImageUsd && a.perPageUsd === b.perPageUsd && a.perMegapixelUsd === b.perMegapixelUsd

async function saveExisting(m: DiscoveredModel): Promise<void> {
  const current = existing(m)
  const d = drafts.value[m.id]
  if (!current || !d) return
  const price = resolvePrice(m)
  if (price === undefined) return
  saving.value = m.id
  rowError.value = null
  savedId.value = null
  try {
    await models.update(current.id, {
      name: current.name,
      upstreamModel: current.upstreamModel,
      kind: current.kind,
      parameterProfile: current.parameterProfile,
      contextWindow: current.contextWindow,
      maxOutputTokens: current.maxOutputTokens,
      isEnabled: current.isEnabled,
      features: d.features,
      residency: current.residencyOverride,
      requestAuthMode: current.requestAuthMode,
    })
    if (price && !followsList(m) && !samePrice(price, current.currentPrice)) await models.addPrice(current.id, price)
    savedId.value = m.id
  } catch (e) {
    rowError.value = { id: m.id, error: e }
  } finally {
    saving.value = null
  }
}

/** Adds one model as chosen in the list. */
async function add(m: DiscoveredModel, confirmSharedName: boolean): Promise<void> {
  // An emptied draft means no price, also when one was suggested.
  const price = drafts.value[m.id] ? resolvePrice(m) : m.price
  const created = await models.create({
    providerId: target.value!.id,
    name: m.id,
    upstreamModel: upstreamName(m),
    kind: m.kind,
    parameterProfile: m.parameterProfile,
    contextWindow: m.contextWindow,
    isEnabled: startsOn(m),
    features: featuresOf(m),
    ...(m.description ? { description: m.description } : {}),
    ...(m.baseModel ? { baseModel: m.baseModel } : {}),
    ...(m.publisher ? { publisher: m.publisher } : {}),
    // Suggested from the deployment type; the admin can change it in the model.
    ...(m.residency ? { residency: m.residency } : {}),
    ...(m.retiresOn ? { providerRetiresOn: m.retiresOn } : {}),
    ...(price ? { price } : {}),
    ...(confirmSharedName ? { confirmSharedName: true } : {}),
  })
  addedCount.value = (addedCount.value ?? 0) + 1
  addedIds.value.push(created.id)
  m.alreadyAdded = true
  selected.value.delete(m.id)
}

async function addSelected(): Promise<void> {
  if (!target.value || !found.value) return
  const list = chosen.value
  const bad = list.filter((m) => resolvePrice(m) === undefined)[0]
  if (bad) {
    editing.value = bad.id
    return
  }
  adding.value = true
  error.value = null
  addedCount.value = 0
  addedIds.value = []
  shared.value = []
  try {
    for (const m of list) {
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
    <template v-else-if="found">
      <p class="flex items-center gap-2 text-ok"><AppIcon name="check_circle" />Connection works. {{ found.length }} models found.</p>
      <section v-if="unlisted.length" aria-labelledby="unlisted-h" class="flex flex-col gap-2">
        <h3 id="unlisted-h" class="text-heading">No longer offered</h3>
        <p class="m-0 text-small text-fg-2">
          {{ target?.name }} no longer lists {{ unlisted.length === 1 ? 'this model' : 'these models' }}. Requests to a model that is gone fail at the provider,
          and a route tries its next target first. Disable or replace {{ unlisted.length === 1 ? 'it' : 'them' }}, or keep {{ unlisted.length === 1 ? 'it' : 'them' }}
          as {{ unlisted.length === 1 ? 'it is' : 'they are' }} if the provider still serves {{ unlisted.length === 1 ? 'it' : 'them' }}.
        </p>
        <UnlistedModelsList :items="unlisted" @changed="reloadUnlisted" />
      </section>
      <p v-if="found.length" class="text-small text-fg-3">
        Context size, capabilities and prices are only filled in when the provider reports them. Most do not report prices, so use Edit to correct capabilities and set prices before you route traffic.
        Azure AI Foundry prices are suggested from Azure's public list prices for the deployment's model and type (Global, Data Zone or Regional); check them against your agreement, and Claude, provisioned and batch deployments are left without a price.
        The deployment type also suggests where a Foundry deployment processes data (Global: External, Data Zone: the resource’s zone, Regional: the provider’s); confirm or change it in the model before you route traffic.
      </p>
      <template v-if="found.length">
        <div v-if="updatable.length" class="flex flex-wrap items-center justify-between gap-3 rounded-input bg-accent-soft px-4 py-3 text-small">
          <span>The provider reports new capabilities for {{ updatable.length }} {{ updatable.length === 1 ? 'model' : 'models' }} you have added. Your own tags are kept.</span>
          <UiButton size="sm" :loading="updating" @click="updateFromProvider(updatable)">Update {{ updatable.length }} shown</UiButton>
        </div>
        <!-- Stays in view while the list scrolls, where there is room for both. -->
        <div class="flex flex-col gap-3 bg-overlay pb-3 [backdrop-filter:var(--blur)] [@media(min-width:760px)_and_(min-height:600px)]:sticky [@media(min-width:760px)_and_(min-height:600px)]:-top-1 [@media(min-width:760px)_and_(min-height:600px)]:z-10" data-test="discover-filters">
          <div class="flex flex-wrap items-center gap-3">
            <SearchField id="discover-search" v-model="filter" label="Search models" placeholder="Search by name or capability" class="min-w-[200px] flex-1" />
            <FilterSelect v-model="kind" label="Kind" :options="kindOptions" />
            <FilterSelect v-model="feature" label="Capability" :options="featureOptions" />
            <FilterSelect v-model="state" label="Show" :options="stateOptions" />
            <FilterSelect v-model="sort" label="Sort by" :options="sortOptions" />
          </div>
          <label class="flex items-center gap-2 text-small">
            <input type="checkbox" :checked="selectable.length > 0 && selectable.every((m) => selected.has(m.id))" :disabled="!selectable.length" @change="toggleAll(($event.target as HTMLInputElement).checked)" />
            Select all shown ({{ selectable.length }} of {{ visible.length }} not yet added)
          </label>
        </div>
        <p v-if="visible.length === 0" class="py-4 text-center text-fg-2">No models match your filters.</p>
        <ul v-else class="flex shrink-0 flex-col divide-y divide-border rounded-input border border-border [&_:is(button,input)]:scroll-mt-40">
          <li v-for="m in visible" :key="m.id">
            <div class="flex items-start gap-3 px-3 py-2" :class="m.alreadyAdded ? 'text-fg-2' : 'hover:bg-hover'">
              <input
                :id="`discover-${m.id}`"
                type="checkbox"
                class="mt-1"
                :aria-label="`Select ${m.id}`"
                :checked="m.alreadyAdded || selected.has(m.id)"
                :disabled="m.alreadyAdded"
                @change="toggle(m.id, ($event.target as HTMLInputElement).checked)"
              />
              <span class="flex min-w-0 flex-1 flex-col gap-0.5">
                <span class="break-all font-mono text-small">{{ m.id }}</span>
                <span v-if="m.description" class="text-caption text-fg-2">{{ m.description }}</span>
                <span class="flex flex-wrap items-center gap-x-3 gap-y-1 text-caption text-fg-3">
                  <span>{{ KIND_LABEL[m.kind] }}</span>
                  <span v-if="m.upstreamModel && m.upstreamModel !== m.id">Sent as <span class="font-mono">{{ m.upstreamModel }}</span></span>
                  <span v-if="m.contextWindow">{{ formatNumber(m.contextWindow) }} tokens</span>
                  <span v-if="listedPrice(m) && (listedPrice(m)!.inputPerMillionUsd || listedPrice(m)!.outputPerMillionUsd)">{{ formatUsd(listedPrice(m)!.inputPerMillionUsd) }} in / {{ formatUsd(listedPrice(m)!.outputPerMillionUsd) }} out per 1M</span>
                  <span v-if="listedPrice(m)?.audioPerMinuteUsd">{{ formatUsd(listedPrice(m)!.audioPerMinuteUsd) }} per audio min</span>
                  <span v-if="listedPrice(m)?.perPageUsd">{{ formatUsd(listedPrice(m)!.perPageUsd) }} per page</span>
                  <span v-if="listedPrice(m)?.perMegapixelUsd">{{ formatUsd(listedPrice(m)!.perMegapixelUsd) }} per MP</span>
                  <span v-if="!listedPrice(m)">{{ !m.alreadyAdded && hasPrice(m) ? 'Price entered' : 'No price' }}</span>
                  <span v-if="m.residency && !m.alreadyAdded">{{ RESIDENCY[m.residency].glyph }} {{ RESIDENCY[m.residency].label }} (from the deployment type)</span>
                  <span v-if="suggestedFrom(m)" :title="suggestedFrom(m)!">{{ suggestedFrom(m)!.split(':')[0] }}<span class="sr-only">: {{ suggestedFrom(m) }}</span></span>
                  <UiBadge v-for="f in featuresOf(m)" :key="f" tone="neutral" :label="featureLabel(f)" />
                  <UiBadge v-if="retiring(m)" :tone="retiring(m)!.tone" :label="retiring(m)!.label" />
                  <UiBadge v-if="m.alreadyAdded" tone="neutral" label="Already added" />
                  <span v-if="sharedWith(m).length">
                    Also offered by {{ sharedWith(m).join(', ') }}: clients call <span class="font-mono">{{ target!.name }}/{{ m.id }}</span>
                  </span>
                  <label v-if="selected.has(m.id)" class="flex min-h-6 items-center gap-1.5 text-fg-2">
                    <input type="checkbox" :checked="startsOn(m)" @change="switches[m.id] = ($event.target as HTMLInputElement).checked" />
                    Switched on when added<span class="sr-only">: {{ m.id }}</span>
                  </label>
                  <span v-if="selected.has(m.id) && !hasPrice(m)" class="text-warn">{{ NO_PRICE }}</span>
                  <span v-if="pendingUpdate(m)?.features.length" class="text-accent-ink">New from provider: {{ pendingUpdate(m)!.features.map(featureLabel).join(', ') }}</span>
                  <span v-if="pendingUpdate(m)?.baseModel" class="text-accent-ink">Base model: <span class="font-mono">{{ pendingUpdate(m)!.baseModel }}</span></span>
                  <span v-if="pendingUpdate(m)?.publisher" class="text-accent-ink">Publisher: {{ pendingUpdate(m)!.publisher }}</span>
                  <span v-if="pendingUpdate(m)?.description" class="text-accent-ink">New description</span>
                </span>
              </span>
              <UiButton v-if="pendingUpdate(m)" size="sm" :loading="updating" @click="updateFromProvider([m])">
                Update<span class="sr-only"> {{ m.id }} from provider</span>
              </UiButton>
              <UiButton size="sm" icon="edit" :aria-expanded="editing === m.id" @click="toggleEditor(m)">
                Edit<span class="sr-only"> {{ m.id }}</span>
              </UiButton>
            </div>

            <div v-if="editing === m.id" class="flex flex-col gap-4 bg-surface-2 px-4 py-4">
              <fieldset class="m-0 flex min-w-0 flex-col gap-2 border-0 p-0">
                <legend class="mb-1 text-small font-medium">Capabilities</legend>
                <div class="flex flex-wrap gap-2">
                  <ToggleChip v-for="f in featureChoices(m)" :key="f" :label="featureLabel(f)" :model-value="peek(m).features.includes(f)" @update:model-value="setFeature(m, f, $event)" />
                </div>
              </fieldset>
              <p v-if="followsList(m)" class="m-0 text-small text-fg-2">
                The price follows the provider's list and is updated daily. To set your own, turn off <em>Price from the provider's list</em> in the model.
              </p>
              <fieldset v-else class="m-0 flex min-w-0 flex-col gap-2 border-0 p-0">
                <legend class="mb-1 text-small font-medium">Price (USD per 1M tokens)</legend>
                <div class="grid gap-3 sm:grid-cols-3">
                  <TextField :model-value="peek(m).price.input" label="Input" inputmode="decimal" :error="priceErrors[m.id]?.input" @update:model-value="setPrice(m, 'input', $event)" />
                  <TextField :model-value="peek(m).price.cached" label="Cached input" inputmode="decimal" hint="Defaults to input." :error="priceErrors[m.id]?.cached" @update:model-value="setPrice(m, 'cached', $event)" />
                  <TextField :model-value="peek(m).price.output" label="Output" inputmode="decimal" :error="priceErrors[m.id]?.output" @update:model-value="setPrice(m, 'output', $event)" />
                  <template v-if="hasAudioTokens(m)">
                    <TextField :model-value="peek(m).price.audioIn" label="Audio input" inputmode="decimal" hint="Empty bills audio as text." :error="priceErrors[m.id]?.audioIn" @update:model-value="setPrice(m, 'audioIn', $event)" />
                    <TextField :model-value="peek(m).price.audioOut" label="Audio output" inputmode="decimal" hint="Empty bills audio as text." :error="priceErrors[m.id]?.audioOut" @update:model-value="setPrice(m, 'audioOut', $event)" />
                  </template>
                  <TextField v-if="hasAudioDuration(m)" :model-value="peek(m).price.audio" label="Audio duration" inputmode="decimal" hint="USD per minute of audio." :error="priceErrors[m.id]?.audio" @update:model-value="setPrice(m, 'audio', $event)" />
                  <TextField v-if="hasPagePrice(m)" :model-value="peek(m).price.page" label="Document page" inputmode="decimal" hint="USD per converted page." :error="priceErrors[m.id]?.page" @update:model-value="setPrice(m, 'page', $event)" />
                  <TextField v-if="hasPicturePrice(m)" :model-value="peek(m).price.image" label="Image" inputmode="decimal" hint="USD per picture." :error="priceErrors[m.id]?.image" @update:model-value="setPrice(m, 'image', $event)" />
                  <TextField v-if="hasMegapixelPrice(m)" :model-value="peek(m).price.megapixel" label="Image megapixel" inputmode="decimal" hint="USD per megapixel (width × height × count)." :error="priceErrors[m.id]?.megapixel" @update:model-value="setPrice(m, 'megapixel', $event)" />
                </div>
                <p v-if="suggestedFrom(m)" class="text-caption text-fg-3">Suggested from {{ suggestedFrom(m) }}.</p>
                <p v-if="m.alreadyAdded" class="text-caption text-fg-3">A changed price is added as a new price from now. Earlier requests keep their old price.</p>
                <p v-else class="text-caption text-fg-3">Leave empty to add the model without a price. Enter 0 for a free model.</p>
              </fieldset>
              <InlineError v-if="rowError?.id === m.id" :message="problemMessage(rowError.error)" />
              <div v-if="m.alreadyAdded" class="flex items-center justify-end gap-3">
                <span v-if="savedId === m.id" class="text-small text-ok" role="status">Saved.</span>
                <UiButton variant="primary" size="sm" :loading="saving === m.id" @click="saveExisting(m)">Save changes</UiButton>
              </div>
              <p v-else class="text-caption text-fg-3">These changes are used when you add this model.</p>
            </div>
          </li>
        </ul>
      </template>
    </template>

    <SharedNameDialog v-model:open="sharedOpen" :problems="shared.map((s) => s.problem)" :action="addShared" />

    <template v-if="step === 'added'" #actions>
      <UiButton @click="step = 'choose'">Add more models</UiButton>
      <UiButton variant="primary" @click="emit('update:open', false)">Done</UiButton>
    </template>
    <template v-else #actions>
      <p v-if="startsOff" class="m-0 mr-auto self-center text-small text-fg-2 max-md:!h-auto" role="status">{{ startsOff }} of {{ chosen.length }} will be added switched off.</p>
      <UiButton @click="emit('update:open', false)">Close</UiButton>
      <UiButton v-if="error && !found" @click="discover">Try again</UiButton>
      <UiButton v-if="found?.length" variant="primary" :loading="adding" :disabled="selected.size === 0" @click="addSelected">
        Add {{ selected.size || '' }} selected
      </UiButton>
    </template>
  </UiDialog>
</template>
