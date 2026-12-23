<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { GATEWAY_ENDPOINTS, REQUEST_OUTCOMES, USAGE_GROUP_BY, type RequestOutcome, type UsageGroupBy, type UsageRequest, type UsageSummaryRow } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import { useProvidersStore } from '@/stores/providers'
import { useUiStore } from '@/stores/ui'
import { useUsageStore } from '@/stores/usage'
import { useDepartmentsStore } from '@/stores/departments'
import { useTeamsStore } from '@/stores/teams'
import { useKeysStore } from '@/stores/keys'
import { useModelOptions } from '@/composables/useModelOptions'
import { KEY_ROLES } from '@/router/nav'
import { IS_DAY, ONE_OF, useQueryFilters } from '@/composables/useQueryFilters'
import { useQueryItem } from '@/composables/useQueryItem'
import { ENDPOINT_LABEL, OUTCOME_LABEL, plural } from '@/utils/labels'
import { PERIODS, periodInstants } from '@/utils/period'
import { problemMessage } from '@/utils/problem'
import { formatDate, formatDateTime, formatMs, formatNumber, formatUsdCost } from '@/utils/format'
import DateTimeText from '@/components/shared/DateTimeText.vue'
import AppIcon from '@/components/ui/AppIcon.vue'
import AsyncState from '@/components/ui/AsyncState.vue'
import DataTable, { type Column } from '@/components/ui/DataTable.vue'
import DetailRow from '@/components/ui/DetailRow.vue'
import DetailSection from '@/components/ui/DetailSection.vue'
import FilterBar from '@/components/ui/FilterBar.vue'
import type { BarFilter } from '@/components/ui/filterBox'
import InlineError from '@/components/ui/InlineError.vue'
import NoMatches from '@/components/ui/NoMatches.vue'
import PageHeader from '@/components/ui/PageHeader.vue'
import Pagination from '@/components/ui/Pagination.vue'
import FilterSelect from '@/components/ui/FilterSelect.vue'
import SummaryTile from '@/components/ui/SummaryTile.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiDrawer from '@/components/ui/UiDrawer.vue'
import UiTabs from '@/components/ui/UiTabs.vue'
import UsageDashboard from '@/components/usage/UsageDashboard.vue'

const PAGE_SIZE = 50
const GROUP_LABEL: Record<UsageGroupBy, string> = {
  department: 'Department',
  team: 'Team',
  key: 'Key',
  model: 'Model',
  provider: 'Provider',
  day: 'Day',
}

type Tab = 'dashboard' | 'requests'
const tabs: { value: Tab; label: string; icon: string }[] = [
  { value: 'dashboard', label: 'Dashboard', icon: 'monitoring' },
  { value: 'requests', label: 'Requests and costs', icon: 'receipt_long' },
]

const route = useRoute()
const router = useRouter()
// Other pages (PII incidents) link to a request as /usage?request=<id>, which lives on the requests tab.
const tab = ref<Tab>(route.query.tab === 'requests' || typeof route.query.request === 'string' ? 'requests' : 'dashboard')
let requestsLoaded = false
const usage = useUsageStore()
const ui = useUiStore()
const departments = useDepartmentsStore()
const teams = useTeamsStore()
const keys = useKeysStore()
const auth = useAuthStore()
const providers = useProvidersStore()
const { options: modelOptions } = useModelOptions()
// Layout rule 2: one filter bar for both tabs, above them, because a filter stands above everything it changes. It is kept in
// the address under the names other pages link with (requestsLink): `?tab=requests&outcome=errors&period=custom&from=2026-11-24`.
// The last 7 days by default. *Endpoint* is the dashboard's only (the request list has no such filter). *Outcome* is in the
// bar on the dashboard, and at the request list on the other tab: a summary of only the failed requests would hide the
// total. The summary's grouping is a view choice, kept in the address too but not a filter.
const OUTCOMES = ['errors', ...REQUEST_OUTCOMES] as const
const query = useQueryFilters(
  { period: '7d', from: '', to: '', departmentId: '', teamId: '', keyId: '', model: '', provider: '', outcome: '', endpoint: '' },
  { period: ONE_OF(PERIODS), from: IS_DAY, to: IS_DAY, outcome: ONE_OF(OUTCOMES), endpoint: ONE_OF(GATEWAY_ENDPOINTS) },
)
const { filters, active } = query
const bar = ref<InstanceType<typeof FilterBar> | null>(null)
const endpointOptions = GATEWAY_ENDPOINTS.map((e) => ({ value: e, label: ENDPOINT_LABEL[e] }))
const { filters: view } = useQueryFilters({ group: 'department' }, { group: ONE_OF(USAGE_GROUP_BY) })
const group = computed(() => view.group as UsageGroupBy)
const page = ref(1)

const lookupId = ref('')
const lookupBusy = ref(false)
const lookupError = ref<unknown>(null)
const lookupMessage = ref<string | null>(null)
const selected = ref<UsageRequest | null>(null)
/** The request whose details are open, in the address: `/usage?tab=requests&request=<id>` can be shared. */
const openId = useQueryItem('request', { tab: 'requests' })
const drawerOpen = computed({
  get: () => openId.value !== null && selected.value?.requestId === openId.value,
  set: (open) => {
    if (!open) openId.value = null
  },
})

/** When the figures were asked for: the pages of the request list and the export cover the same time as the summary. */
const askedAt = ref(new Date())
const dates = computed(() => periodInstants(filters.period, filters.from, filters.to, askedAt.value))
const groupOptions = USAGE_GROUP_BY.map((value) => ({ value, label: GROUP_LABEL[value] }))
const departmentOptions = computed(() => departments.items.map((d) => ({ value: d.id, label: d.name })))
const teamOptions = computed(() =>
  teams.items.filter((t) => !filters.departmentId || t.departmentId === filters.departmentId).map((t) => ({ value: t.id, label: t.name, hint: t.departmentName ?? undefined })),
)
// A viewer may not list keys, so the filter is not offered; a key chosen in the summary (or by a link) still shows as set.
const canListKeys = computed(() => auth.hasAnyRole(KEY_ROLES))
const chosenKey = ref({ id: '', name: '' })
const keyOptions = computed(() => {
  const options: { value: string; label: string; hint?: string }[] = keys.items
    .filter((k) => (!filters.departmentId || k.departmentId === filters.departmentId) && (!filters.teamId || k.teamId === filters.teamId))
    .map((k) => ({ value: k.id, label: k.name, hint: [k.teamName, k.departmentName].filter(Boolean).join(' · ') }))
  if (!canListKeys.value && filters.keyId) options.push({ value: filters.keyId, label: chosenKey.value.id === filters.keyId ? chosenKey.value.name : 'One key' })
  return options
})
const modelChipOptions = computed(() => {
  const names = new Set(modelOptions.value.map((m) => m.name))
  if (filters.model) names.add(filters.model)
  return [...names].sort((a, b) => a.localeCompare(b)).map((n) => ({ value: n, label: n }))
})
// The summary groups requests no provider handled (refused by the gateway first) under "-".
const providerChipOptions = computed(() => {
  const names = new Set(providers.items.map((p) => p.name))
  if (filters.provider && filters.provider !== '-') names.add(filters.provider)
  return [...[...names].sort((a, b) => a.localeCompare(b)).map((n) => ({ value: n, label: n })), { value: '-', label: 'No provider (refused)' }]
})
const outcomeOptions = [{ value: 'errors', label: 'All errors' }, ...REQUEST_OUTCOMES.map((o) => ({ value: o, label: OUTCOME_LABEL[o].label }))]
const chips = computed<BarFilter[]>(() => [
  { key: 'departmentId', label: 'Department', plural: 'Departments', any: 'All departments', options: departmentOptions.value },
  { key: 'teamId', label: 'Team', plural: 'Teams', any: 'All teams', options: teamOptions.value },
  { key: 'model', label: 'Model', plural: 'Models', any: 'All models', options: modelChipOptions.value },
  ...(canListKeys.value || filters.keyId ? [{ key: 'keyId', label: 'Key', plural: 'Keys', any: 'All keys', options: keyOptions.value }] : []),
  ...(auth.isGatewayAdmin || filters.provider ? [{ key: 'provider', label: 'Provider', plural: 'Providers', any: 'All providers', options: providerChipOptions.value }] : []),
  ...(tab.value === 'dashboard'
    ? [
        { key: 'outcome', label: 'Outcome', plural: 'Outcomes', any: 'All requests', options: outcomeOptions },
        { key: 'endpoint', label: 'Endpoint', plural: 'Endpoints', any: 'All endpoints', options: endpointOptions },
      ]
    : []),
])

// A team or key outside the chosen department (or team) no longer applies.
watch(() => filters.departmentId, () => {
  if (filters.teamId && !teams.items.some((t) => t.id === filters.teamId && t.departmentId === filters.departmentId)) filters.teamId = ''
})
watch(() => [filters.departmentId, filters.teamId], () => {
  if (filters.keyId && !keys.items.some((k) => k.id === filters.keyId && (!filters.teamId || k.teamId === filters.teamId) && (!filters.departmentId || k.departmentId === filters.departmentId))) filters.keyId = ''
})
const scope = computed(() => ({
  ...(filters.departmentId && { departmentId: filters.departmentId }),
  ...(filters.teamId && { teamId: filters.teamId }),
  ...(filters.keyId && { keyId: filters.keyId }),
  ...(filters.model && { model: filters.model }),
  ...(filters.provider && { provider: filters.provider }),
}))
const requestScope = computed(() => ({
  ...scope.value,
  ...(filters.outcome === 'errors' ? { errors: true } : filters.outcome ? { outcome: filters.outcome as RequestOutcome } : {}),
}))
const showingErrors = computed(() => filters.outcome !== '' && filters.outcome !== 'Success')
/** How many requests the filters leave, whichever tab counts them. The last count stays while a new one is read, as the figures do. */
const count = computed(() => {
  const total = tab.value === 'dashboard' ? usage.metrics?.totals.requests : usage.summary?.totalRequests
  return total === undefined ? '' : plural(total, 'request')
})
const exportUrl = computed(() => usage.exportCsvUrl({ ...dates.value, ...scope.value }))

async function load(): Promise<void> {
  askedAt.value = new Date()
  await Promise.all([
    usage.loadSummary({ ...dates.value, ...scope.value, groupBy: group.value }),
    usage.loadRequests({ ...dates.value, ...requestScope.value, page: page.value, pageSize: PAGE_SIZE }),
  ])
}

// A change of a filter or the grouping (by a chip, a link, back or forward) starts again at the first page. While the
// dashboard shows, the requests tab loads when it is opened.
watch(() => ({ ...filters, group: view.group }), () => {
  page.value = 1
  askedAt.value = new Date()
  if (tab.value === 'requests') void load()
  else requestsLoaded = false
})

function goTo(next: number): void {
  page.value = next
  void usage.loadRequests({ ...dates.value, ...requestScope.value, page: next, pageSize: PAGE_SIZE })
}

function openRequest(request: UsageRequest): void {
  selected.value = request
  openId.value = request.requestId
}

async function lookup(): Promise<void> {
  const id = lookupId.value.trim()
  lookupError.value = null
  lookupMessage.value = null
  if (!id) {
    lookupMessage.value = 'Enter a request ID to look it up.'
    return
  }
  lookupBusy.value = true
  try {
    openRequest(await usage.lookup(id))
  } catch (e) {
    lookupError.value = e
  } finally {
    lookupBusy.value = false
  }
}

/** Looks up the request that the address names. */
function openFromAddress(id: string | null): void {
  if (!id || selected.value?.requestId === id) return
  tab.value = 'requests'
  lookupId.value = id
  void lookup()
}
watch(openId, openFromAddress)

/** Summary rows by day before the oldest kept record are monthly totals (yyyy-mm): there are no requests to list. */
const canListErrors = (row: UsageSummaryRow) => row.errors > 0 && !(group.value === 'day' && row.key.length === 7)

/** A row of whole requests can be filtered by; a month of totals cannot (as above), nor a name the row does not have. */
const canFilter = (row: UsageSummaryRow) => row.key !== '' && !(group.value === 'day' && row.key.length === 7)
function set(key: string, value: string): void {
  if (key in filters) filters[key as keyof typeof filters] = value
}

/** Filters by one summary row: its department, team, key, model, provider or day. */
function filterBy(row: UsageSummaryRow): void {
  if (group.value === 'department') {
    filters.departmentId = row.key
    filters.teamId = ''
    filters.keyId = ''
  } else if (group.value === 'team') {
    filters.teamId = row.key
    filters.keyId = ''
  } else if (group.value === 'key') {
    chosenKey.value = { id: row.key, name: row.label }
    filters.keyId = row.key
  } else if (group.value === 'model') {
    filters.model = row.key
  } else if (group.value === 'provider') {
    filters.provider = row.key
  } else {
    filters.period = 'custom'
    filters.from = row.key.slice(0, 10)
    filters.to = row.key.slice(0, 10)
  }
}
function showErrors(row: UsageSummaryRow): void {
  filterBy(row)
  showAllErrors()
}

function showAllErrors(): void {
  filters.outcome = 'errors'
  document.getElementById('requests-h')?.scrollIntoView({ block: 'start' })
}

const summaryColumns: Column[] = [
  { key: 'label', label: 'Name' },
  { key: 'requests', label: 'Requests', align: 'right' },
  { key: 'tokens', label: 'Tokens', align: 'right' },
  { key: 'costUsd', label: 'Cost', align: 'right' },
  { key: 'errors', label: 'Errors', align: 'right' },
]
const requestColumns: Column[] = [
  { key: 'requestId', label: 'Request' },
  { key: 'timestamp', label: 'Time' },
  { key: 'keyName', label: 'Key' },
  { key: 'costUsd', label: 'Cost', align: 'right' },
  { key: 'outcome', label: 'Outcome' },
]

function openRequestsTab(): void {
  if (requestsLoaded) return
  requestsLoaded = true
  void load()
}

watch(() => route.query.tab, (value) => {
  const next: Tab = value === 'requests' ? 'requests' : 'dashboard'
  if (next !== tab.value) tab.value = next
  // The request list has no endpoint filter: dropped once the address shows that tab.
  if (next === 'requests' && filters.endpoint) {
    filters.endpoint = ''
    ui.notify('Endpoint filter removed: requests and costs cannot be filtered by endpoint.')
  }
})

watch(tab, (value) => {
  const query = { ...route.query, tab: value === 'dashboard' ? undefined : value }
  if (query.tab === undefined) delete query.tab
  if (route.query.tab !== query.tab) void router.replace({ query })
  if (value === 'requests') openRequestsTab()
})

onMounted(() => {
  void departments.load()
  void teams.load()
  if (canListKeys.value) void keys.load()
  if (auth.isGatewayAdmin && !providers.loaded) void providers.load()
  if (tab.value === 'requests') openRequestsTab()
  openFromAddress(openId.value)
})
</script>

<template>
  <PageHeader title="Usage" description="Requests, cost, tokens and timings. Metadata only, never prompt or response content.">
    <UiButton :href="exportUrl" icon="download" :disabled="!exportUrl" download>Export CSV</UiButton>
  </PageHeader>

  <UiTabs id="usage" v-model="tab" :tabs="tabs" label="Usage views" class="mb-6" />

  <FilterBar
    ref="bar" class="mb-6" label="Filter usage" :count="count" :query="query" :period="{ idPrefix: 'usage', presets: ['24h', '7d', '30d', '90d', 'month', 'custom'] }" :filters="chips"
  />

  <div v-if="tab === 'dashboard'" id="usage-panel-dashboard" role="tabpanel" aria-labelledby="usage-tab-dashboard">
    <UsageDashboard :filters="filters" @filter="set">
      <template v-if="active.length" #no-requests><NoMatches what="requests" :filters="chips" :query="query" longest="90d" /></template>
    </UsageDashboard>
  </div>

  <div v-else id="usage-panel-requests" role="tabpanel" aria-labelledby="usage-tab-requests">
    <section aria-labelledby="summary-h" class="mb-8">
      <h2 id="summary-h" class="sr-only">Summary</h2>
      <AsyncState :loading="usage.summaryLoading" :error="usage.summaryError" :empty="!usage.summary" @retry="load">
        <div v-if="usage.summary" class="mb-6 grid grid-cols-2 gap-3 md:grid-cols-4" data-test="usage-totals">
          <SummaryTile title="Requests" :value="formatNumber(usage.summary.totalRequests)" :quiet="!usage.summary.totalRequests" />
          <SummaryTile title="Cost" :value="formatUsdCost(usage.summary.totalCostUsd)" :quiet="!usage.summary.totalCostUsd" />
          <SummaryTile title="Tokens" :value="formatNumber(usage.summary.totalInputTokens + usage.summary.totalOutputTokens)" :quiet="!usage.summary.totalInputTokens && !usage.summary.totalOutputTokens" />
          <SummaryTile title="Errors" :value="formatNumber(usage.summary.totalErrors)" :quiet="!usage.summary.totalErrors">
            <button v-if="usage.summary.totalErrors > 0" type="button" class="inline-flex min-h-6 items-center text-left font-medium text-accent-ink underline max-md:min-h-11" @click="showAllErrors">Show failed requests</button>
          </SummaryTile>
        </div>
        <div class="mb-3 flex flex-wrap items-center justify-between gap-3">
          <h3 class="text-heading">By {{ GROUP_LABEL[group].toLowerCase() }}</h3>
          <!-- Layout audit step 10 (rule 3): a compact select with its label beside it, at the heading it changes. -->
          <FilterSelect v-model="view.group" label="Group by" :options="groupOptions" />
        </div>
        <p v-if="usage.summary?.monthlyTotalsBefore" class="mb-3 flex items-start gap-2 text-small text-fg-2">
          <AppIcon name="info" :size="18" class="mt-px shrink-0" />
          Usage before {{ formatDate(usage.summary.monthlyTotalsBefore) }} is only kept as monthly totals (data retention, see Settings). Those months count in full, and by day they show as one row per month.
        </p>
        <DataTable :columns="summaryColumns" :rows="usage.summary?.rows ?? []" :row-key="(r) => r.key" caption="Usage summary" empty-text="No usage in this period.">
          <template #cell-label="{ row }">
            <button v-if="canFilter(row)" type="button" class="inline-flex min-h-6 items-center text-left font-medium underline decoration-border-strong underline-offset-4 hover:text-accent-ink hover:decoration-current max-md:min-h-11" data-test="filter-by" @click.stop="filterBy(row)">
              {{ row.label }}<span class="sr-only">: show only this</span>
            </button>
            <span v-else class="font-medium">{{ row.label }}</span>
          </template>
          <template #cell-requests="{ row }">{{ formatNumber(row.requests) }}</template>
          <template #cell-tokens="{ row }">{{ formatNumber(row.inputTokens + row.outputTokens) }}</template>
          <template #cell-costUsd="{ row }">{{ formatUsdCost(row.costUsd) }}</template>
          <template #cell-errors="{ row }">
            <button v-if="canListErrors(row)" type="button" class="inline-flex min-h-6 min-w-6 items-center justify-end font-medium text-accent-ink underline max-md:min-h-11 max-md:min-w-11" @click.stop="showErrors(row)">
              {{ formatNumber(row.errors) }}<span class="sr-only"> failed requests for {{ row.label }}: show them</span>
            </button>
            <template v-else>{{ formatNumber(row.errors) }}</template>
          </template>
        </DataTable>
      </AsyncState>
    </section>

    <section aria-labelledby="requests-h" class="mb-8">
      <div class="mb-3 flex flex-wrap items-start justify-between gap-3">
        <div class="flex flex-wrap items-center gap-x-4 gap-y-2">
          <h2 id="requests-h" class="scroll-mt-4 text-heading">{{ showingErrors ? 'Failed requests' : 'Requests' }}</h2>
          <FilterSelect v-model="filters.outcome" label="Outcome" :options="[{ value: '', label: 'All requests' }, ...outcomeOptions]" data-test="outcome" />
          <p class="text-small text-fg-2" aria-live="polite" data-test="request-count">{{ usage.requestsLoading ? '' : plural(usage.requests.total, 'request') }}</p>
        </div>
        <!-- Layout audit step 10 (rule 4): looking up one request is its own small form at the list it belongs to. -->
        <form class="flex flex-col gap-1 max-md:w-full" role="search" aria-label="Look up a request" novalidate data-test="lookup" @submit.prevent="lookup">
          <span class="flex items-center gap-2">
            <label for="lookup-id" class="sr-only">Request ID</label>
            <input
              id="lookup-id" v-model="lookupId" type="search" autocomplete="off" spellcheck="false" placeholder="Request ID"
              aria-describedby="lookup-hint" :aria-invalid="lookupMessage ? 'true' : undefined" :aria-errormessage="lookupMessage ? 'lookup-message' : undefined"
              class="field-input w-72 min-w-0 font-mono max-md:w-auto max-md:flex-1"
            />
            <UiButton type="submit" :loading="lookupBusy">Look up</UiButton>
          </span>
          <span id="lookup-hint" class="text-caption text-fg-3">From the x-request-id response header.</span>
          <span v-if="lookupMessage" id="lookup-message" class="text-caption text-danger" role="alert">{{ lookupMessage }}</span>
        </form>
      </div>
      <InlineError v-if="lookupError" :message="problemMessage(lookupError)" class="mb-3" />
      <AsyncState :loading="usage.requestsLoading" :error="usage.requestsError" :empty="!usage.requestsLoaded" @retry="load">
        <DataTable
          :columns="requestColumns"
          :rows="usage.requests.items"
          :row-key="(r) => r.requestId"
          caption="Requests in this period"
          :empty-text="showingErrors ? 'No failed requests in this period.' : 'No requests in this period.'"
          :clearable="active.length > 0"
          clickable
          @clear="bar?.clear()"
          @row-click="openRequest"
        >
          <template #cell-requestId="{ row }"><span class="font-mono text-small">{{ row.requestId }}</span></template>
          <template #cell-timestamp="{ row }"><DateTimeText :value="row.timestamp" /></template>
          <template #cell-keyName="{ row }">
            <span class="font-medium">{{ row.keyName }}</span>
            <span class="block text-caption text-fg-3"><span lang="sv">{{ row.teamName }}</span> · <span lang="sv">{{ row.departmentName }}</span></span>
          </template>
          <template #cell-costUsd="{ row }">{{ formatUsdCost(row.costUsd) }}</template>
          <template #cell-outcome="{ row }">
            <UiBadge :tone="OUTCOME_LABEL[row.outcome].tone" :label="OUTCOME_LABEL[row.outcome].label" />
            <span class="ml-2 text-caption text-fg-3">{{ row.statusCode }}</span>
            <span v-if="row.errorCode" class="block font-mono text-caption text-fg-3">{{ row.errorCode }}</span>
          </template>
        </DataTable>
        <Pagination v-if="usage.requests.total > PAGE_SIZE" :page="page" :page-size="PAGE_SIZE" :total="usage.requests.total" label="Request pages" @update:page="goTo" />
      </AsyncState>
    </section>

  </div>

  <UiDrawer v-model:open="drawerOpen" :title="selected?.keyName ?? 'Request'" mono :subtitle="selected?.requestId">
    <template v-if="selected">
      <DetailSection title="Request">
        <DetailRow label="Time">{{ formatDateTime(selected.timestamp, true) }}</DetailRow>
        <DetailRow label="Outcome">
          <UiBadge :tone="OUTCOME_LABEL[selected.outcome].tone" :label="OUTCOME_LABEL[selected.outcome].label" />
          <span class="ml-2 text-fg-3">{{ selected.statusCode }}</span>
        </DetailRow>
        <DetailRow label="Endpoint"><span class="font-mono">{{ selected.endpoint }}</span></DetailRow>
        <DetailRow label="Streamed">{{ selected.streamed ? 'Yes' : 'No' }}</DetailRow>
        <DetailRow v-if="selected.errorCode" label="Error code"><span class="font-mono">{{ selected.errorCode }}</span></DetailRow>
        <DetailRow v-if="selected.piiCategories" label="PII found">
          <span class="font-mono">{{ selected.piiCategories }}</span>
          <span v-if="selected.piiActionApplied" class="ml-2 text-fg-3">{{ selected.piiActionApplied }}</span>
        </DetailRow>
        <DetailRow v-if="selected.guardFlags" label="Content guard"><span class="font-mono">{{ selected.guardFlags }}</span></DetailRow>
      </DetailSection>
      <DetailSection title="Owner">
        <DetailRow label="Key">{{ selected.keyName }} <span class="font-mono text-fg-3">{{ selected.keyPrefix }}</span></DetailRow>
        <DetailRow label="Team"><span lang="sv">{{ selected.teamName }}</span></DetailRow>
        <DetailRow label="Department"><span lang="sv">{{ selected.departmentName }}</span></DetailRow>
      </DetailSection>
      <DetailSection title="Routing">
        <DetailRow label="Requested model"><span class="font-mono">{{ selected.requestedModel }}</span></DetailRow>
        <DetailRow v-if="selected.routingRuleName" label="Routing rule">{{ selected.routingRuleName }}</DetailRow>
        <DetailRow v-if="selected.viaKeyId" label="Made through"><span class="font-mono text-small">{{ selected.viaKeyId }}</span> (the integration’s credential key)</DetailRow>
        <DetailRow v-if="selected.runId" label="Run"><span class="font-mono text-small">{{ selected.runId }}</span><span v-if="selected.step"> · {{ selected.step }}</span></DetailRow>
        <DetailRow label="Provider">{{ selected.providerName ?? '—' }}</DetailRow>
        <DetailRow label="Upstream model"><span class="font-mono">{{ selected.upstreamModel ?? '—' }}</span></DetailRow>
        <DetailRow label="Fallbacks">{{ formatNumber(selected.fallbackCount) }}</DetailRow>
      </DetailSection>
      <DetailSection title="Cost and speed">
        <DetailRow label="Input tokens">{{ formatNumber(selected.inputTokens) }}</DetailRow>
        <DetailRow label="Cached input">{{ formatNumber(selected.cachedInputTokens) }}</DetailRow>
        <DetailRow v-if="selected.cacheWriteInputTokens" label="Written to cache">{{ formatNumber(selected.cacheWriteInputTokens) }}</DetailRow>
        <DetailRow v-if="selected.audioInputTokens" label="Audio input">{{ formatNumber(selected.audioInputTokens) }}</DetailRow>
        <DetailRow label="Output tokens">{{ formatNumber(selected.outputTokens) }}</DetailRow>
        <DetailRow v-if="selected.reasoningTokens" label="Reasoning">{{ formatNumber(selected.reasoningTokens) }}</DetailRow>
        <DetailRow v-if="selected.audioOutputTokens" label="Audio output">{{ formatNumber(selected.audioOutputTokens) }}</DetailRow>
        <DetailRow v-if="selected.images" label="Images">{{ formatNumber(selected.images) }}</DetailRow>
        <DetailRow label="Cost">{{ formatUsdCost(selected.costUsd) }}</DetailRow>
        <DetailRow label="Latency">{{ formatMs(selected.latencyMs) }}</DetailRow>
        <DetailRow v-if="selected.upstreamMs !== null" label="Provider time">{{ formatMs(selected.upstreamMs) }}</DetailRow>
        <DetailRow v-if="selected.upstreamMs !== null" label="Gateway overhead">{{ formatMs(Math.max(0, selected.latencyMs - selected.upstreamMs)) }}</DetailRow>
        <DetailRow v-if="selected.timeToFirstTokenMs !== null" label="Time to first token">{{ formatMs(selected.timeToFirstTokenMs) }}</DetailRow>
        <DetailRow v-if="selected.providerFirstTokenMs != null" label="Provider first token">{{ formatMs(selected.providerFirstTokenMs) }}</DetailRow>
      </DetailSection>
    </template>
  </UiDrawer>
</template>
