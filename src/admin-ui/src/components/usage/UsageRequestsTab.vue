<script setup lang="ts">
import { computed, onActivated, onDeactivated, ref, watch } from 'vue'
import { USAGE_GROUP_BY, type UsageGroupBy, type UsageRequest, type UsageSummaryRow } from '@/api/types'
import { useQueryItem } from '@/composables/useQueryItem'
import { useUsageStore } from '@/stores/usage'
import { formatDate, formatNumber, formatUsdCost } from '@/utils/format'
import { OUTCOME_LABEL, plural } from '@/utils/labels'
import { problemMessage } from '@/utils/problem'
import DateTimeText from '../shared/DateTimeText.vue'
import AppIcon from '../ui/AppIcon.vue'
import AsyncState from '../ui/AsyncState.vue'
import DataTable, { type Column } from '../ui/DataTable.vue'
import FilterSelect from '../ui/FilterSelect.vue'
import InlineError from '../ui/InlineError.vue'
import Pagination from '../ui/Pagination.vue'
import SummaryTile from '../ui/SummaryTile.vue'
import UiBadge from '../ui/UiBadge.vue'
import UiButton from '../ui/UiButton.vue'
import UsageRequestDrawer from './UsageRequestDrawer.vue'
import { OUTCOME_OPTIONS, isMonthOfTotals, type UsageQuery } from './useUsageQuery'

/** *Requests and costs*: the summary, the request list, and one request's details. Kept alive, so that it comes back as it was left. */
const props = defineProps<{ by: UsageQuery }>()
const emit = defineEmits<{ (e: 'clear'): void }>()

const PAGE_SIZE = 50
const GROUP_LABEL: Record<UsageGroupBy, string> = {
  department: 'Department',
  team: 'Team',
  key: 'Key',
  model: 'Model',
  provider: 'Provider',
  day: 'Day',
}

const groupOptions = USAGE_GROUP_BY.map((value) => ({ value, label: GROUP_LABEL[value] }))

const usage = useUsageStore()
// The page's one set of filters, itself reactive.
const { filters, view } = props.by
const page = ref(1)
const showingErrors = computed(() => filters.outcome !== '' && filters.outcome !== 'Success')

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

const loadPage = () => usage.loadRequests({ ...props.by.dates, ...props.by.requestScope, page: page.value, pageSize: PAGE_SIZE })
async function load(): Promise<void> {
  props.by.ask()
  await Promise.all([usage.loadSummary({ ...props.by.dates, ...props.by.scope, groupBy: props.by.group }), loadPage()])
}

// A change of a filter or the grouping (by a chip, a link, back or forward) starts again at the first page. While the
// dashboard shows, that waits until this tab is opened.
let shown = false
let stale = true
function loadWhenShown(): void {
  if (!shown || !stale) return
  stale = false
  void load()
}
watch(() => ({ ...filters, group: view.group }), () => {
  page.value = 1
  stale = true
  loadWhenShown()
})
onActivated(() => {
  shown = true
  loadWhenShown()
})
onDeactivated(() => (shown = false))

function goTo(next: number): void {
  page.value = next
  void loadPage()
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
watch(openId, (id) => {
  if (!id || selected.value?.requestId === id) return
  lookupId.value = id
  void lookup()
}, { immediate: true })

function showErrors(row: UsageSummaryRow): void {
  props.by.filterBy(row)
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
</script>

<template>
  <div id="usage-panel-requests" role="tabpanel" aria-labelledby="usage-tab-requests">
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
          <h3 class="text-heading">By {{ GROUP_LABEL[by.group].toLowerCase() }}</h3>
          <!-- Layout audit step 10 (rule 3): a compact select with its label beside it, at the heading it changes. -->
          <FilterSelect v-model="view.group" label="Group by" :options="groupOptions" />
        </div>
        <p v-if="usage.summary?.monthlyTotalsBefore" class="mb-3 flex items-start gap-2 text-small text-fg-2">
          <AppIcon name="info" :size="18" class="mt-px shrink-0" />
          Usage before {{ formatDate(usage.summary.monthlyTotalsBefore) }} is only kept as monthly totals (data retention, see Settings). Those months count in full, and by day they show as one row per month.
        </p>
        <DataTable :columns="summaryColumns" :rows="usage.summary?.rows ?? []" :row-key="(r) => r.key" caption="Usage summary" empty-text="No usage in this period.">
          <template #cell-label="{ row }">
            <button v-if="row.key !== '' && !isMonthOfTotals(row, by.group)" type="button" class="inline-flex min-h-6 items-center text-left font-medium underline decoration-border-strong underline-offset-4 hover:text-accent-ink hover:decoration-current max-md:min-h-11" data-test="filter-by" @click.stop="by.filterBy(row)">
              {{ row.label }}<span class="sr-only">: show only this</span>
            </button>
            <span v-else class="font-medium">{{ row.label }}</span>
          </template>
          <template #cell-requests="{ row }">{{ formatNumber(row.requests) }}</template>
          <template #cell-tokens="{ row }">{{ formatNumber(row.inputTokens + row.outputTokens) }}</template>
          <template #cell-costUsd="{ row }">{{ formatUsdCost(row.costUsd) }}</template>
          <template #cell-errors="{ row }">
            <button v-if="row.errors > 0 && !isMonthOfTotals(row, by.group)" type="button" class="inline-flex min-h-6 min-w-6 items-center justify-end font-medium text-accent-ink underline max-md:min-h-11 max-md:min-w-11" @click.stop="showErrors(row)">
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
          <FilterSelect v-model="filters.outcome" label="Outcome" :options="[{ value: '', label: 'All requests' }, ...OUTCOME_OPTIONS]" data-test="outcome" />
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
          :clearable="by.query.active.value.length > 0"
          clickable
          @clear="emit('clear')"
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

    <UsageRequestDrawer v-model:open="drawerOpen" :request="selected" />
  </div>
</template>
