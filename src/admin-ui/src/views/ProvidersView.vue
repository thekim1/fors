<script setup lang="ts">
import { computed, onMounted, ref, toRef, watch } from 'vue'
import { useRoute, useRouter, type LocationQueryRaw } from 'vue-router'
import type { Model, Provider } from '@/api/types'
import { ONE_OF, useQueryFilters } from '@/composables/useQueryFilters'
import { useTabQuery } from '@/composables/useTabQuery'
import { useSortedPage } from '@/composables/useTableView'
import DiscoverModelsDialog from '@/components/providers/DiscoverModelsDialog.vue'
import ModelFormDrawer from '@/components/providers/ModelFormDrawer.vue'
import ProviderFormDrawer from '@/components/providers/ProviderFormDrawer.vue'
import UnlistedModelsDialog from '@/components/providers/UnlistedModelsDialog.vue'
import { formatUnitPrice } from '@/components/providers/priceDraft'
import AsyncState from '@/components/ui/AsyncState.vue'
import DataTable, { type Column } from '@/components/ui/DataTable.vue'
import FilterBar from '@/components/ui/FilterBar.vue'
import type { BarFilter } from '@/components/ui/filterBox'
import MenuButton from '@/components/ui/MenuButton.vue'
import Pagination from '@/components/ui/Pagination.vue'
import PageHeader from '@/components/ui/PageHeader.vue'
import ResidencyLabel from '@/components/shared/ResidencyLabel.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiTabs from '@/components/ui/UiTabs.vue'
import { useModelsStore } from '@/stores/models'
import { useProvidersStore } from '@/stores/providers'
import { formatDate, formatNumber, formatUsd } from '@/utils/format'
import { KIND_LABEL, MODEL_FEATURES, PRICE_MODE_LABEL, PROVIDER_TYPE_LABEL, RESIDENCY, featureLabel, matches, plural } from '@/utils/labels'
import { retirement } from '@/utils/retirement'

const providers = useProvidersStore()
const models = useModelsStore()

const route = useRoute()
const router = useRouter()
// Layout rule 6: Providers and Models are tabs in the address (?tab=models). An older link's ?show=models opens Models.
const segment = useTabQuery(['providers', 'models'] as const)
if (route.query.show === 'models') {
  const query: LocationQueryRaw = { ...route.query, tab: 'models' }
  delete query.show
  void router.replace({ query })
}
const providerDrawer = ref(false)
const modelDrawer = ref(false)
const providerId = ref<string | null>(null)
const modelId = ref<string | null>(null)

// Models providers no longer list (docs/model-availability.md): ?unlisted=<provider id>, or ?unlisted=all, opens the review.
const unlistedOpen = ref(typeof route.query.unlisted === 'string')
const unlistedProvider = ref<string | null>(typeof route.query.unlisted === 'string' && route.query.unlisted !== 'all' ? route.query.unlisted : null)
const unlistedTotal = computed(() => providers.items.reduce((n, p) => n + (p.unlistedCount ?? 0), 0))
function reviewUnlisted(providerId: string | null): void {
  unlistedProvider.value = providerId
  unlistedOpen.value = true
}
watch(unlistedOpen, (open) => {
  if (!open && route.query.unlisted !== undefined) {
    const query: LocationQueryRaw = { ...route.query }
    delete query.unlisted
    void router.replace({ query })
  }
})

const editingProvider = computed(() => providers.items.find((p) => p.id === providerId.value) ?? null)
const editingModel = computed(() => models.items.find((m) => m.id === modelId.value) ?? null)
const noProviders = computed(() => providers.items.length === 0)
/** Azure OpenAI cannot list its deployments, so with nothing else there is nothing to discover. */
const canDiscover = computed(() => providers.items.some((p) => p.type !== 'AzureOpenAI'))
const discovering = ref(false)

const tabs = computed(() => [
  { value: 'providers' as const, label: `Providers (${providers.items.length})` },
  { value: 'models' as const, label: `Models (${models.items.length})` },
])

const providerColumns: Column[] = [
  { key: 'name', label: 'Provider', sortable: true },
  { key: 'type', label: 'Type', sortable: true },
  { key: 'residency', label: 'Residency', sortable: true },
  { key: 'status', label: 'Status', sortable: true },
  { key: 'models', label: 'Models', align: 'right', sortable: true },
]
const modelColumns: Column[] = [
  { key: 'name', label: 'Model', sortable: true },
  { key: 'provider', label: 'Provider', sortable: true },
  { key: 'kind', label: 'Kind', sortable: true },
  { key: 'features', label: 'Capabilities' },
  { key: 'context', label: 'Context', align: 'right', sortable: true },
  { key: 'price', label: 'USD per 1M tokens (in / out)', align: 'right', sortable: true },
  { key: 'status', label: 'Status', sortable: true },
]

// Layout rule 2: the search and chips, kept in the address (?tab=models&kind=Chat&q=gpt). Search and status are shared by
// the two tabs; the others belong to one of them and are dropped when the other tab opens.
const PRICE_FILTERS = ['priced', 'unpriced', 'List', 'Manual', 'Unlisted']
const query = useQueryFilters(
  { q: '', status: '', type: '', residency: '', provider: '', kind: '', capability: '', price: '' },
  { status: ONE_OF(['enabled', 'disabled', 'drained', 'retiring']), price: ONE_OF(PRICE_FILTERS) },
)
const { filters, active } = query
const bar = ref<InstanceType<typeof FilterBar> | null>(null)
const OWN: Record<'providers' | 'models', string[]> = { providers: ['type', 'residency'], models: ['provider', 'kind', 'capability', 'price'] }
// After the address shows the new tab: a change made before would be written over the tab's own change of the address.
watch(() => route.query.tab, () => {
  const other = segment.value === 'models' ? OWN.providers : OWN.models
  for (const key of other) filters[key as keyof typeof filters] = ''
  if (filters.status === (segment.value === 'models' ? 'drained' : 'retiring')) filters.status = '' // the other tab's
})
const ALL = ''
const includes = (query: string, ...values: (string | null | undefined)[]) => values.some((v) => v?.toLowerCase().includes(query))

// Providers: search, filters, sorting
const providerSearch = toRef(filters, 'q')
const providerType = toRef(filters, 'type')
const providerResidency = toRef(filters, 'residency')
const providerStatus = toRef(filters, 'status')

const providerTypeOptions = computed(() =>
  ([...new Set(providers.items.map((p) => p.type))].map((t) => ({ value: t, label: PROVIDER_TYPE_LABEL[t] })).sort((a, b) => a.label.localeCompare(b.label))),
)
const residencyOptions = computed(() =>
  ([...new Set([...providers.items.map((p) => p.residency), ...models.items.flatMap((m) => m.residency ?? [])])].map((r) => ({ value: r, label: RESIDENCY[r].label }))),
)
const statusOptions = ([
  { value: 'enabled', label: 'Enabled' },
  { value: 'disabled', label: 'Disabled' },
  { value: 'drained', label: 'Drained' },
])

const filteredProviders = computed(() => {
  const q = providerSearch.value.trim().toLowerCase()
  return providers.items.filter((p) => {
    if (providerType.value !== ALL && p.type !== providerType.value) return false
    if (providerResidency.value !== ALL && p.residency !== providerResidency.value) return false
    if (providerStatus.value === 'enabled' && !p.isEnabled) return false
    if (providerStatus.value === 'disabled' && p.isEnabled) return false
    if (providerStatus.value === 'drained' && !p.isDrained) return false
    return !q || includes(q, p.name, p.displayName, p.baseUrl, PROVIDER_TYPE_LABEL[p.type])
  })
})
const providerView = useSortedPage(
  filteredProviders,
  {
    name: (p) => p.name,
    type: (p) => PROVIDER_TYPE_LABEL[p.type],
    residency: (p) => RESIDENCY[p.residency].label,
    status: (p) => (p.isEnabled ? (p.isDrained ? 1 : 0) : 2),
    models: (p) => p.deploymentCount,
  },
  { key: 'name' },
  { restartOn: () => ({ ...filters }) },
)
const providerPage = providerView.page
const providersFiltering = computed(() => active.value.length > 0)
const providerChips = computed<BarFilter[]>(() => [
  { key: 'type', label: 'Type', plural: 'Types', any: 'All types', options: providerTypeOptions.value },
  { key: 'residency', label: 'Residency', plural: 'Residencies', any: 'All residencies', options: residencyOptions.value },
  { key: 'status', label: 'Status', plural: 'Statuses', any: 'All statuses', options: statusOptions },
])

// Models: search, filters, sorting
const modelSearch = toRef(filters, 'q')
const modelProvider = toRef(filters, 'provider')
const modelKind = toRef(filters, 'kind')
const modelFeature = toRef(filters, 'capability')
const modelStatus = toRef(filters, 'status')
const modelPrice = toRef(filters, 'price')

const modelProviderOptions = computed(() =>
  ([...new Map(models.items.map((m) => [m.providerId, m.providerName ?? m.providerId])).entries()].map(([value, label]) => ({ value, label })).sort((a, b) => a.label.localeCompare(b.label))),
)
const kindOptions = (Object.entries(KIND_LABEL).map(([value, label]) => ({ value, label })))
const featureOptions = computed(() => {
  const present = new Set(models.items.flatMap((m) => m.features))
  const known = MODEL_FEATURES.filter((f) => present.has(f))
  const other = [...present].filter((f) => !(MODEL_FEATURES as readonly string[]).includes(f)).sort()
  return ([...known, ...other].map((f) => ({ value: f, label: featureLabel(f) })))
})
const modelStatusOptions = ([
  { value: 'enabled', label: 'Enabled' },
  { value: 'disabled', label: 'Disabled' },
  { value: 'retiring', label: 'Retiring' },
])
const priceOptions = ([
  { value: 'priced', label: 'Has price' },
  { value: 'unpriced', label: 'No price' },
  { value: 'List', label: 'From price list' },
  { value: 'Manual', label: 'Set by hand' },
  { value: 'Unlisted', label: 'Not in price list' },
])

const filteredModels = computed(() => {
  const q = modelSearch.value.trim().toLowerCase()
  return models.items.filter((m) => {
    if (modelProvider.value !== ALL && m.providerId !== modelProvider.value) return false
    if (modelKind.value !== ALL && m.kind !== modelKind.value) return false
    if (modelFeature.value !== ALL && !m.features.includes(modelFeature.value)) return false
    if (modelStatus.value === 'enabled' && !m.isEnabled) return false
    if (modelStatus.value === 'disabled' && m.isEnabled) return false
    if (modelStatus.value === 'retiring' && !m.retiresOn) return false
    if (modelPrice.value === 'priced' && !m.currentPrice) return false
    if (modelPrice.value === 'unpriced' && m.currentPrice) return false
    if (['List', 'Manual', 'Unlisted'].includes(modelPrice.value) && m.priceMode !== modelPrice.value) return false
    return !q || includes(q, m.name, m.upstreamModel, m.providerName, ...m.features)
  })
})
/** Their models get no requests, whatever the model's own switch says. */
const offProviders = computed(() => new Map(providers.items.filter((p) => !p.isEnabled || p.isDrained).map((p) => [p.id, p.isEnabled ? 'Provider drained' : 'Provider disabled'])))
const modelView = useSortedPage(
  filteredModels,
  {
    name: (m) => m.name,
    provider: (m) => m.providerName,
    kind: (m) => m.kind,
    context: (m) => m.contextWindow,
    price: (m) => m.currentPrice?.inputPerMillionUsd,
    status: (m) => (!m.isEnabled ? 2 : offProviders.value.has(m.providerId) ? 1 : 0),
  },
  { key: 'name' },
  { restartOn: () => ({ ...filters }) },
)
const modelPage = modelView.page
const modelsFiltering = computed(() => active.value.length > 0)
const modelChips = computed<BarFilter[]>(() => [
  { key: 'provider', label: 'Provider', plural: 'Providers', any: 'All providers', options: modelProviderOptions.value },
  { key: 'kind', label: 'Kind', plural: 'Kinds', any: 'All kinds', options: kindOptions },
  { key: 'status', label: 'Status', plural: 'Statuses', any: 'All statuses', options: modelStatusOptions },
  { key: 'capability', label: 'Capability', plural: 'Capabilities', any: 'Any capability', options: featureOptions.value },
  { key: 'price', label: 'Price', any: 'Any price', options: priceOptions },
])

async function load(): Promise<void> {
  await Promise.all([providers.load(), models.load()])
}

function openProvider(provider: Provider | null): void {
  providerId.value = provider?.id ?? null
  providerDrawer.value = true
}
function openModel(model: Model | null): void {
  modelId.value = model?.id ?? null
  modelDrawer.value = true
}
function create(): void {
  if (segment.value === 'providers') openProvider(null)
  else openModel(null)
}

onMounted(load)
</script>

<template>
  <PageHeader title="Providers & models" description="Providers are the services that run models. Routes send requests to their models.">
    <span v-if="segment === 'models' && noProviders" id="new-model-reason" class="text-small text-fg-3 max-md:basis-full">Add a provider first.</span>
    <UiButton v-if="segment === 'models' && canDiscover" icon="search" class="max-md:hidden" @click="discovering = true">Discover models</UiButton>
    <UiButton
      variant="primary"
      icon="add"
      :disabled="segment === 'models' && noProviders"
      :aria-describedby="segment === 'models' && noProviders ? 'new-model-reason' : undefined"
      @click="create"
    >{{ segment === 'providers' ? 'New provider' : 'New model' }}</UiButton>
    <MenuButton v-if="segment === 'models' && canDiscover" label="More actions" :items="[{ key: 'discover', label: 'Discover models', icon: 'search', phoneOnly: true }]" @select="discovering = true" />
  </PageHeader>

  <AsyncState :loading="providers.loading || models.loading" :error="providers.error ?? models.error" :empty="!providers.loaded || !models.loaded" @retry="load">
    <div class="flex flex-col gap-4">
      <UiTabs id="providers" v-model="segment" :tabs="tabs" label="Providers and models" />
    </div>
    <div :id="`providers-panel-${segment}`" role="tabpanel" :aria-labelledby="`providers-tab-${segment}`" class="mt-4 flex flex-col gap-4">
      <div v-if="unlistedTotal > 0" class="flex flex-wrap items-center justify-between gap-3 rounded-input bg-warn-soft px-4 py-3 text-small" data-test="unlisted-banner">
        <span>{{ plural(unlistedTotal, 'model') }} {{ unlistedTotal === 1 ? 'is' : 'are' }} no longer offered by {{ unlistedTotal === 1 ? 'its provider' : 'their providers' }}.</span>
        <UiButton size="sm" @click="reviewUnlisted(null)">Review</UiButton>
      </div>
      <FilterBar
        v-if="segment === 'providers'" key="providers" ref="bar" label="Filter providers" :query="query" :filters="providerChips"
        :count="matches(filteredProviders.length, providers.items.length, 'provider')"
        :search="{ id: 'provider-search', label: 'Search providers', placeholder: 'Search by name, type or URL' }"
      />
      <FilterBar
        v-else key="models" ref="bar" label="Filter models" :query="query" :filters="modelChips"
        :count="matches(filteredModels.length, models.items.length, 'model')"
        :search="{ id: 'model-search', label: 'Search models', placeholder: 'Search by name, provider or capability' }"
      />

      <DataTable
        v-if="segment === 'providers'"
        :columns="providerColumns"
        :rows="providerView.paged.value"
        :row-key="(p) => p.id"
        caption="Providers"
        clickable
        :clearable="providersFiltering"
        :sort-key="providerView.sortKey.value"
        :sort-dir="providerView.sortDir.value"
        :empty-text="providersFiltering ? 'No providers match your filters.' : 'No providers yet. Add one to start serving models.'"
        @row-click="openProvider"
        @sort="providerView.toggleSort"
        @clear="bar?.clear()"
      >
        <template #cell-name="{ row }">
          <span class="flex flex-col">
            <span class="font-mono font-medium">{{ row.name }}</span>
            <span v-if="row.displayName" class="text-caption text-fg-3">{{ row.displayName }}</span>
          </span>
        </template>
        <template #cell-type="{ row }">{{ PROVIDER_TYPE_LABEL[row.type] }}</template>
        <template #cell-residency="{ row }"><ResidencyLabel :residency="row.residency" /></template>
        <template #cell-status="{ row }">
          <span class="flex flex-wrap gap-1.5">
            <span v-if="row.isEnabled" class="text-small text-fg-2">Enabled</span><UiBadge v-else tone="neutral" label="Disabled" />
            <UiBadge v-if="row.isDrained" tone="neutral" label="Drained" />
            <UiBadge v-if="row.unlistedCount" tone="warn" :label="`${row.unlistedCount} no longer offered`" />
          </span>
        </template>
        <template #cell-models="{ row }">{{ row.deploymentCount }}</template>
      </DataTable>

      <DataTable
        v-else
        :columns="modelColumns"
        :rows="modelView.paged.value"
        :row-key="(m) => m.id"
        caption="Models"
        clickable
        :clearable="modelsFiltering"
        :sort-key="modelView.sortKey.value"
        :sort-dir="modelView.sortDir.value"
        :empty-text="modelsFiltering ? 'No models match your filters.' : 'No models yet. Add one so routes have something to send requests to.'"
        @row-click="openModel"
        @sort="modelView.toggleSort"
        @clear="bar?.clear()"
      >
        <template #cell-name="{ row }">
          <span class="flex flex-col">
            <span class="font-mono font-medium">{{ row.name }}</span>
            <span class="font-mono text-caption text-fg-3">{{ row.upstreamModel }}</span>
            <span v-if="row.publicName !== row.name" class="text-caption text-fg-3">
              Other providers have this name; clients call <span class="font-mono">{{ row.publicName }}</span>
            </span>
          </span>
        </template>
        <template #cell-provider="{ row }">
          <span class="flex flex-col">
            <span>{{ row.providerName }}</span>
            <ResidencyLabel v-if="row.residency" :residency="row.residency" />
          </span>
        </template>
        <template #cell-kind="{ row }">{{ KIND_LABEL[row.kind] }}</template>
        <template #cell-features="{ row }">
          <span v-if="row.features.length" class="flex flex-wrap gap-1"><UiBadge v-for="f in row.features" :key="f" tone="neutral" :label="featureLabel(f)" /></span>
          <!-- Another kind of model says what it does by its kind; a chat model without them has none set. -->
          <span v-else class="text-fg-3">{{ row.kind === 'Chat' ? 'Not set' : '—' }}</span>
        </template>
        <template #cell-context="{ row }">{{ row.contextWindow == null ? '—' : formatNumber(row.contextWindow) }}</template>
        <template #cell-price="{ row }">
          <span v-if="row.currentPrice">{{ formatUnitPrice(row.currentPrice) ?? `${formatUsd(row.currentPrice.inputPerMillionUsd)} / ${formatUsd(row.currentPrice.outputPerMillionUsd)}` }}</span>
          <span v-else class="text-fg-3">No price</span>
          <span class="block text-caption text-fg-3">{{ PRICE_MODE_LABEL[row.priceMode] }}</span>
        </template>
        <template #cell-status="{ row }">
          <span class="flex flex-wrap gap-1.5">
            <UiBadge v-if="!row.isEnabled" tone="neutral" label="Disabled" />
            <UiBadge v-else-if="offProviders.has(row.providerId)" tone="neutral" :label="offProviders.get(row.providerId)!" />
            <span v-else class="text-small text-fg-2">Enabled</span>
            <UiBadge v-if="row.unlistedSince && !row.unlistedAcknowledged" tone="warn" :label="`Not offered since ${formatDate(row.unlistedSince)}`" />
            <UiBadge v-else-if="row.unlistedSince" tone="neutral" label="Not listed, kept" />
            <UiBadge v-if="retirement(row)" :tone="retirement(row)!.tone" :label="retirement(row)!.label" />
          </span>
        </template>
      </DataTable>

      <Pagination
        v-if="segment === 'providers' && providerView.sorted.value.length > providerView.pageSize"
        v-model:page="providerPage"
        :page-size="providerView.pageSize"
        :total="providerView.sorted.value.length"
        label="Provider pages"
      />
      <Pagination
        v-if="segment === 'models' && modelView.sorted.value.length > modelView.pageSize"
        v-model:page="modelPage"
        :page-size="modelView.pageSize"
        :total="modelView.sorted.value.length"
        label="Model pages"
      />

      <p v-if="segment === 'providers' && providers.items.length > 0" class="text-small text-fg-3">
        {{ plural(providers.items.reduce((n, p) => n + p.deploymentCount, 0), 'model') }} across {{ plural(providers.items.length, 'provider') }}.
        <template v-if="providersFiltering">Showing {{ filteredProviders.length }} of {{ providers.items.length }} providers.</template>
      </p>
      <p v-else-if="segment === 'models' && modelsFiltering && models.items.length > 0" class="text-small text-fg-3">
        Showing {{ formatNumber(filteredModels.length) }} of {{ plural(models.items.length, 'model') }}.
      </p>
    </div>
  </AsyncState>

  <ProviderFormDrawer v-model:open="providerDrawer" :provider="editingProvider" />
  <ModelFormDrawer v-model:open="modelDrawer" :model="editingModel" :providers="providers.items" />
  <DiscoverModelsDialog v-model:open="discovering" :providers="providers.items" @update:open="$event || providers.load()" />
  <UnlistedModelsDialog v-model:open="unlistedOpen" :provider-id="unlistedProvider" @changed="providers.load()" />
</template>
