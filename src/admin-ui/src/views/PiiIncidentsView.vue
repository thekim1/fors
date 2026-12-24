<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { RouterLink } from 'vue-router'
import { PII_CATEGORIES, type PiiAction, type PiiHint } from '@/api/types'
import { KEY_ROLES } from '@/router/nav'
import { useAuthStore } from '@/stores/auth'
import { useUsageStore } from '@/stores/usage'
import { useDepartmentsStore } from '@/stores/departments'
import { useTeamsStore } from '@/stores/teams'
import { useKeysStore } from '@/stores/keys'
import { IS_DAY, IS_ID, ONE_OF, useQueryFilters } from '@/composables/useQueryFilters'
import { OUTCOME_LABEL, PII_ACTION_LABEL, PII_HINT_LABEL, piiCategoryLabel } from '@/utils/labels'
import { formatNumber, quietZero } from '@/utils/format'
import { PERIODS, periodInstants } from '@/utils/period'
import DateTimeText from '@/components/shared/DateTimeText.vue'
import AsyncState from '@/components/ui/AsyncState.vue'
import DataTable, { type Column } from '@/components/ui/DataTable.vue'
import FilterBar from '@/components/ui/FilterBar.vue'
import type { BarFilter } from '@/components/ui/filterBox'
import PageHeader from '@/components/ui/PageHeader.vue'
import Pagination from '@/components/ui/Pagination.vue'
import SummaryTile from '@/components/ui/SummaryTile.vue'
import UiBadge from '@/components/ui/UiBadge.vue'

const PAGE_SIZE = 50
const ACTIONS = Object.keys(PII_ACTION_LABEL) as PiiAction[]

const auth = useAuthStore()
const usage = useUsageStore()
const departments = useDepartmentsStore()
const teams = useTeamsStore()
const keys = useKeysStore()
// Layout rule 2: the filters are one row of chips, kept in the address (`?period=7d&category=Email`), applied as they change.
const query = useQueryFilters(
  { period: '30d', from: '', to: '', department: '', team: '', key: '', category: '', action: '' },
  {
    period: ONE_OF(PERIODS), from: IS_DAY, to: IS_DAY, department: IS_ID, team: IS_ID, key: IS_ID,
    category: (v) => /^\p{L}[\p{L}0-9 _-]{0,29}$/u.test(v), action: ONE_OF(ACTIONS),
  },
)
const { filters } = query
const page = ref(1)

const departmentOptions = computed(() => departments.items.map((d) => ({ value: d.id, label: d.name })))
const teamOptions = computed(() =>
  teams.items.filter((t) => !filters.department || t.departmentId === filters.department).map((t) => ({ value: t.id, label: t.name, hint: t.departmentName ?? undefined })),
)
// A viewer may not list keys, so the filter is not offered; one that a link sets still shows, to be taken away.
const canListKeys = computed(() => auth.hasAnyRole(KEY_ROLES))
const keyOptions = computed(() => {
  const options: { value: string; label: string; hint?: string }[] = keys.items
    .filter((k) => (!filters.department || k.departmentId === filters.department) && (!filters.team || k.teamId === filters.team))
    .map((k) => ({ value: k.id, label: k.name, hint: [k.teamName, k.departmentName].filter(Boolean).join(' · ') }))
  if (!canListKeys.value && filters.key) options.push({ value: filters.key, label: report.value?.items.find((i) => i.keyId === filters.key)?.keyName ?? 'One key' })
  return options
})
// The built-in categories, and each filter of the administrators' own that found something in the period.
const categories = computed(() => [...new Set<string>([...PII_CATEGORIES, ...(report.value?.categories.map((c) => c.category) ?? []), ...(filters.category ? [filters.category] : [])])])
const categoryOptions = computed(() => categories.value.map((c) => ({ value: c, label: piiCategoryLabel(c) })))
const actionOptions = ACTIONS.map((a) => ({ value: a, label: PII_ACTION_LABEL[a].label }))
const chips = computed<BarFilter[]>(() => [
  { key: 'department', label: 'Department', plural: 'Departments', any: 'All departments', options: departmentOptions.value },
  { key: 'category', label: 'Category', plural: 'Categories', any: 'All categories', options: categoryOptions.value },
  { key: 'action', label: 'Action', plural: 'Actions', any: 'All actions', options: actionOptions },
  { key: 'team', label: 'Team', plural: 'Teams', any: 'All teams', options: teamOptions.value },
  ...(canListKeys.value || filters.key ? [{ key: 'key', label: 'Key', plural: 'Keys', any: 'All keys', options: keyOptions.value }] : []),
])

// A team or key outside the chosen department (or team) no longer applies.
watch(() => filters.department, () => {
  if (filters.team && !teams.items.some((t) => t.id === filters.team && t.departmentId === filters.department)) filters.team = ''
})
watch(() => [filters.department, filters.team], () => {
  if (filters.key && !keys.items.some((k) => k.id === filters.key && (!filters.team || k.teamId === filters.team) && (!filters.department || k.departmentId === filters.department))) filters.key = ''
})

const report = computed(() => usage.piiIncidents)
const filtered = computed(() => filters.category !== '' || filters.action !== '')
const categoryTiles = computed(() =>
  categories.value.map((c) => {
    const row = report.value?.categories.find((x) => x.category === c)
    return { category: c, requests: row?.requests ?? 0, occurrences: row?.occurrences ?? 0 }
  }),
)
const actionTiles = computed(() => ACTIONS.map((a) => ({ action: a, requests: report.value?.actions.find((x) => x.action === a)?.requests ?? 0 })))
const actionRequests = (action: PiiAction) => actionTiles.value.find((t) => t.action === action)?.requests ?? 0
// Layout rules 8 and 9: four tiles answer "is personal data getting through?"; every count is in the table under them.
const mostFound = computed(() => {
  const top = categoryTiles.value.reduce((best, t) => (t.requests > best.requests ? t : best), categoryTiles.value[0]!)
  return top.requests > 0 ? top : null
})

async function load(): Promise<void> {
  await usage.loadPiiIncidents({
    ...periodInstants(filters.period, filters.from, filters.to),
    ...(filters.department && { departmentId: filters.department }),
    ...(filters.team && { teamId: filters.team }),
    ...(filters.key && { keyId: filters.key }),
    ...(filters.category && { category: filters.category }),
    ...(filters.action && { action: filters.action as PiiAction }),
    page: page.value,
    pageSize: PAGE_SIZE,
  })
}

// A change of any filter (by a chip, a link, back or forward) starts again at the first page.
watch(() => ({ ...filters }), () => {
  page.value = 1
  void load()
})

function setPage(next: number): void {
  page.value = next
  void load()
}

function clearListFilters(): void {
  filters.category = ''
  filters.action = ''
}

const hintText = (hints: readonly PiiHint[]) => hints.map((h) => PII_HINT_LABEL[h]).join(' · ')

const columns: Column[] = [
  { key: 'timestamp', label: 'Time' },
  { key: 'keyName', label: 'Key' },
  { key: 'categories', label: 'Found' },
  { key: 'action', label: 'Action' },
  { key: 'model', label: 'Model' },
  { key: 'outcome', label: 'Outcome' },
  { key: 'requestId', label: 'Request' },
]

onMounted(() => {
  void departments.load()
  void teams.load()
  if (canListKeys.value) void keys.load()
  void load()
})
</script>

<template>
  <PageHeader
    title="PII incidents"
    description="Requests in which the gateway found personal data, and what it did. The values are never stored, only what kind they were, how many, and a few facts that help tell a false positive."
  />

  <FilterBar
    class="mb-6" label="Filter incidents" :query="query" :period="{ idPrefix: 'pii' }" :filters="chips"
    :count="report ? `${formatNumber(report.total)} ${report.total === 1 ? 'request' : 'requests'} with PII` : ''"
  />

  <AsyncState :loading="usage.piiIncidentsLoading" :error="usage.piiIncidentsError" :empty="!report" @retry="load">
    <template v-if="report">
      <section aria-labelledby="pii-summary-h" class="mb-8">
        <h2 id="pii-summary-h" class="mb-3 text-heading">Summary</h2>
        <p class="mb-3 text-fg-2">The category and action filters apply to the list below, not to these figures.</p>
        <div class="mb-4 grid grid-cols-2 gap-3 md:[grid-template-columns:repeat(auto-fit,minmax(200px,1fr))]" data-testid="pii-tiles">
          <SummaryTile title="Requests with PII" :value="formatNumber(report.totalIncidents)" :quiet="!report.totalIncidents" />
          <SummaryTile
            title="Most found"
            :value="mostFound ? piiCategoryLabel(mostFound.category) : '—'"
            :quiet="!mostFound"
            :detail="mostFound ? `${formatNumber(mostFound.requests)} ${mostFound.requests === 1 ? 'request' : 'requests'}` : 'None found'"
          />
          <SummaryTile title="Blocked" :value="formatNumber(actionRequests('Block'))" :quiet="!actionRequests('Block')" />
          <SummaryTile title="Redacted" :value="formatNumber(actionRequests('Redact'))" :quiet="!actionRequests('Redact')" />
        </div>
        <table class="w-full max-w-xl text-small" data-testid="pii-counts">
          <caption class="sr-only">Requests with PII by category and by action</caption>
          <thead>
            <tr class="border-b border-border text-left text-fg-2">
              <th scope="col" class="py-1.5 pr-4 font-medium"><span class="sr-only">Category or action</span></th>
              <th scope="col" class="py-1.5 pr-4 text-right font-medium">Requests</th>
              <th scope="col" class="py-1.5 text-right font-medium">Values found</th>
            </tr>
          </thead>
          <tbody>
            <tr><th scope="colgroup" colspan="3" class="pt-3 pb-1 text-left font-medium text-fg-2">By category</th></tr>
            <tr v-for="tile in categoryTiles" :key="tile.category" class="border-b border-border">
              <th scope="row" class="py-1.5 pr-4 text-left font-normal">{{ piiCategoryLabel(tile.category) }}</th>
              <td class="py-1.5 pr-4 text-right tabular" :class="quietZero(tile.requests)">{{ formatNumber(tile.requests) }}</td>
              <td class="py-1.5 text-right tabular" :class="quietZero(tile.occurrences)">{{ formatNumber(tile.occurrences) }}</td>
            </tr>
          </tbody>
          <tbody>
            <tr><th scope="colgroup" colspan="3" class="pt-3 pb-1 text-left font-medium text-fg-2">By action</th></tr>
            <tr v-for="tile in actionTiles" :key="tile.action" class="border-b border-border">
              <th scope="row" class="py-1.5 pr-4 text-left font-normal">{{ PII_ACTION_LABEL[tile.action].label }}</th>
              <td class="py-1.5 pr-4 text-right tabular" :class="quietZero(tile.requests)">{{ formatNumber(tile.requests) }}</td>
              <td class="py-1.5 text-right text-fg-3"><span aria-hidden="true">—</span><span class="sr-only">Not counted per action</span></td>
            </tr>
          </tbody>
        </table>
      </section>

      <section aria-labelledby="pii-list-h">
        <h2 id="pii-list-h" class="mb-3 text-heading">Incidents</h2>
        <p v-if="report.totalIncidents === 0" class="mb-3 rounded-card bg-surface-2 p-4 text-fg-2" data-testid="pii-explainer">
          PII scanning is set per key. A key with PII policy <strong>Off</strong> is not scanned, so its requests never show up here.
          Choose Allow (detect and record), Redact, Block or On-prem on the key to start recording incidents.
        </p>
        <p v-if="auth.hasRole('gateway-admin') && report.totalIncidents > 0" class="mb-3 text-fg-2" data-test="pii-exceptions-link">
          Email addresses and phone numbers that should not count, such as a switchboard’s, are listed under
          <RouterLink :to="{ name: 'settings', params: { section: 'personal-data' } }" class="text-accent-ink underline">Settings › Personal data</RouterLink>.
        </p>
        <DataTable
          :columns="columns"
          :rows="report.items"
          :row-key="(r) => r.requestId"
          caption="Requests with PII"
          :clearable="filtered"
          :empty-text="filtered ? 'No incidents match these filters.' : 'No PII found in this period.'"
          @clear="clearListFilters"
        >
          <template #cell-timestamp="{ row }"><DateTimeText :value="row.timestamp" seconds /></template>
          <template #cell-keyName="{ row }">
            <span class="font-medium">{{ row.keyName }}</span> <span class="font-mono text-caption text-fg-3">{{ row.keyPrefix }}</span>
            <span class="block text-caption text-fg-3"><span lang="sv">{{ row.teamName }}</span> · <span lang="sv">{{ row.departmentName }}</span></span>
          </template>
          <template #cell-categories="{ row }">
            <ul class="flex flex-wrap gap-1">
              <li v-for="f in row.categories" :key="f.category">
                <UiBadge :dot="false">{{ piiCategoryLabel(f.category) }} × {{ formatNumber(f.count) }}</UiBadge>
              </li>
            </ul>
            <p v-if="row.hints.length" class="mb-0 mt-1 max-w-xs text-caption text-fg-2" data-test="pii-hints">{{ hintText(row.hints) }}</p>
          </template>
          <template #cell-action="{ row }"><UiBadge :tone="PII_ACTION_LABEL[row.action].tone" :label="PII_ACTION_LABEL[row.action].label" /></template>
          <template #cell-model="{ row }">
            <span class="font-mono text-small">{{ row.requestedModel }}</span>
            <span class="block text-caption text-fg-3">{{ row.providerName ?? '—' }} · <span class="font-mono">{{ row.endpoint }}</span></span>
          </template>
          <template #cell-outcome="{ row }">
            <UiBadge :tone="OUTCOME_LABEL[row.outcome].tone" :label="OUTCOME_LABEL[row.outcome].label" />
            <span class="ml-2 text-caption text-fg-3">{{ row.statusCode }}</span>
          </template>
          <template #cell-requestId="{ row }">
            <RouterLink :to="{ name: 'usage', query: { request: row.requestId } }" class="inline-block max-w-36 truncate align-bottom font-mono text-small text-accent-ink underline" :title="row.requestId">
              {{ row.requestId }}
            </RouterLink>
          </template>
        </DataTable>
        <Pagination :page="page" :page-size="PAGE_SIZE" :total="report.total" label="Incident pages" @update:page="setPage" />
      </section>
    </template>
  </AsyncState>
</template>
