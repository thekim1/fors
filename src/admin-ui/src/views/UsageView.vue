<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useUiStore } from '@/stores/ui'
import { useUsageStore } from '@/stores/usage'
import { plural } from '@/utils/labels'
import FilterBar from '@/components/ui/FilterBar.vue'
import NoMatches from '@/components/ui/NoMatches.vue'
import PageHeader from '@/components/ui/PageHeader.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiTabs from '@/components/ui/UiTabs.vue'
import UsageDashboard from '@/components/usage/UsageDashboard.vue'
import UsageRequestsTab from '@/components/usage/UsageRequestsTab.vue'
import { useUsageQuery, type UsageTab } from '@/components/usage/useUsageQuery'

const tabs: { value: UsageTab; label: string; icon: string }[] = [
  { value: 'dashboard', label: 'Dashboard', icon: 'monitoring' },
  { value: 'requests', label: 'Requests and costs', icon: 'receipt_long' },
]

const route = useRoute()
const router = useRouter()
const usage = useUsageStore()
const ui = useUiStore()
// Other pages (PII incidents) link to a request as /usage?request=<id>, which lives on the requests tab.
const namesRequest = () => typeof route.query.request === 'string'
const tab = ref<UsageTab>(route.query.tab === 'requests' || namesRequest() ? 'requests' : 'dashboard')
const by = useUsageQuery(tab)
const bar = ref<InstanceType<typeof FilterBar> | null>(null)

/** How many requests the filters leave, whichever tab counts them. The last count stays while a new one is read, as the figures do. */
const count = computed(() => {
  const total = tab.value === 'dashboard' ? usage.metrics?.totals.requests : usage.summary?.totalRequests
  return total === undefined ? '' : plural(total, 'request')
})
const exportUrl = computed(() => usage.exportCsvUrl({ ...by.dates, ...by.scope }))
// The export covers the time until the filters were last changed.
watch(() => ({ ...by.filters }), by.ask)

function set(key: string, value: string): void {
  if (key in by.filters) by.filters[key as keyof typeof by.filters] = value
}

watch(namesRequest, (named) => {
  if (named) tab.value = 'requests'
})
watch(() => route.query.tab, (value) => {
  const next: UsageTab = value === 'requests' ? 'requests' : 'dashboard'
  if (next !== tab.value) tab.value = next
  // The request list has no endpoint filter: dropped once the address shows that tab.
  if (next === 'requests' && by.filters.endpoint) {
    by.filters.endpoint = ''
    ui.notify('Endpoint filter removed: requests and costs cannot be filtered by endpoint.')
  }
})
watch(tab, (value) => {
  const query = { ...route.query, tab: value === 'dashboard' ? undefined : value }
  if (query.tab === undefined) delete query.tab
  if (route.query.tab !== query.tab) void router.replace({ query })
})

onMounted(by.loadChoices)
</script>

<template>
  <PageHeader title="Usage" description="Requests, cost, tokens and timings. Metadata only, never prompt or response content.">
    <UiButton :href="exportUrl" icon="download" :disabled="!exportUrl" download>Export CSV</UiButton>
  </PageHeader>

  <UiTabs id="usage" v-model="tab" :tabs="tabs" label="Usage views" class="mb-6" />

  <FilterBar
    ref="bar" class="mb-6" label="Filter usage" :count="count" :query="by.query" :period="{ idPrefix: 'usage', presets: ['24h', '7d', '30d', '90d', 'month', 'custom'] }" :filters="by.chips"
  />

  <div v-if="tab === 'dashboard'" id="usage-panel-dashboard" role="tabpanel" aria-labelledby="usage-tab-dashboard">
    <UsageDashboard :filters="by.filters" @filter="set">
      <template v-if="by.query.active.value.length" #no-requests><NoMatches what="requests" :filters="by.chips" :query="by.query" longest="90d" /></template>
    </UsageDashboard>
  </div>

  <KeepAlive>
    <UsageRequestsTab v-if="tab === 'requests'" :by="by" @clear="bar?.clear()" />
  </KeepAlive>
</template>
