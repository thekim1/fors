<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { api } from '@/api'
import type { MissingCostModel, MissingCosts } from '@/api/types'
import { IS_DAY, ONE_OF, useQueryFilters } from '@/composables/useQueryFilters'
import { useUiStore } from '@/stores/ui'
import { formatDate, formatNumber, formatUsdCost } from '@/utils/format'
import { periodRange } from '@/utils/period'
import { problemMessage } from '@/utils/problem'
import AppIcon from '@/components/ui/AppIcon.vue'
import CheckField from '@/components/ui/CheckField.vue'
import ConfirmDialog from '@/components/ui/ConfirmDialog.vue'
import DataTable from '@/components/ui/DataTable.vue'
import FilterBar from '@/components/ui/FilterBar.vue'
import InlineError from '@/components/ui/InlineError.vue'
import UiButton from '@/components/ui/UiButton.vue'

const ui = useUiStore()
const PERIODS = ['30d', '90d', 'month', 'custom']
const query = useQueryFilters({ period: '30d', from: '', to: '' }, { period: ONE_OF(PERIODS), from: IS_DAY, to: IS_DAY })
const found = ref<MissingCosts | null>(null)
const chosen = ref<Set<string>>(new Set())
const searching = ref(false)
const searchError = ref<unknown>(null)
const confirmOpen = ref(false)

// Changing the period makes what was found stale.
watch(() => ({ ...query.filters }), () => (found.value = null))

const columns = [
  { key: 'model', label: 'Model' },
  { key: 'requests', label: 'Requests', align: 'right' as const },
  { key: 'costUsd', label: 'Missing cost', align: 'right' as const },
]
const selected = computed(() => found.value?.models.filter((m) => chosen.value.has(m.modelId)) ?? [])
const requests = computed(() => selected.value.reduce((sum, m) => sum + m.requests, 0))
const cost = computed(() => selected.value.reduce((sum, m) => sum + m.costUsd, 0))
const consequence = computed(
  () =>
    `${formatNumber(requests.value)} requests recorded as free get a cost, ${formatUsdCost(cost.value)} in total. Reports and the budget pages show it at once. It cannot be undone.`,
)

async function search(): Promise<void> {
  searching.value = true
  searchError.value = null
  try {
    const range = periodRange(query.filters.period, query.filters.from, query.filters.to)
    found.value = await api.usage.missingCosts({
      from: new Date(`${range.from}T00:00:00`).toISOString(),
      to: new Date(`${range.to}T23:59:59.999`).toISOString(),
    })
    chosen.value = new Set(found.value.models.map((m) => m.modelId))
  } catch (e) {
    found.value = null
    searchError.value = e
  } finally {
    searching.value = false
  }
}

function choose(model: MissingCostModel, on: boolean): void {
  const next = new Set(chosen.value)
  if (on) next.add(model.modelId)
  else next.delete(model.modelId)
  chosen.value = next
}

/** One call fills in a limited number of requests; the same call goes on until none are left. */
async function fill(): Promise<void> {
  const { from: start, to: end } = found.value!
  const modelIds = selected.value.map((m) => m.modelId)
  let filled = 0
  let more = true
  while (more) {
    const result = await api.usage.fillMissingCosts({ from: start, to: end, modelIds })
    filled += result.requests
    more = result.more && result.requests > 0
  }
  ui.notify(`${formatNumber(filled)} costs filled in`)
  await search()
}
</script>

<template>
  <div class="flex flex-col items-start gap-4 text-fg-2">
    <p class="m-0">
      A request made before its model has a price is recorded with no cost. When the price has been added, the cost can be filled in here, at the
      price that applied then or, before the model’s first price, at that first price. A cost that was already charged never changes.
    </p>
    <div class="flex flex-wrap items-center gap-2">
      <FilterBar label="Period to search" :query="query" :period="{ idPrefix: 'missing-costs', presets: PERIODS }" />
      <UiButton size="sm" icon="search" :loading="searching" data-test="find-missing" @click="search">Find missing costs</UiButton>
    </div>
    <InlineError v-if="searchError" :message="problemMessage(searchError)" />

    <template v-if="found">
      <p v-if="found.models.length === 0" class="m-0" role="status">No costs are missing in this period.</p>
      <template v-else>
        <DataTable :columns="columns" :rows="found.models" :row-key="(m) => m.modelId" caption="Models with missing costs" class="w-full">
          <template #cell-model="{ row }">
            <CheckField
              :model-value="chosen.has(row.modelId)"
              :label="row.model"
              :description="row.beforeFirstPrice ? `${row.providerName} · ${formatNumber(row.beforeFirstPrice)} before its first price` : row.providerName"
              @update:model-value="choose(row, $event)"
            />
          </template>
          <template #cell-requests="{ row }">{{ formatNumber(row.requests) }}</template>
          <template #cell-costUsd="{ row }">{{ formatUsdCost(row.costUsd) }}</template>
        </DataTable>
        <p class="m-0">Leave out a model that was meant to be free then. Searched from {{ formatDate(found.from) }} to {{ formatDate(found.to) }}.</p>
        <UiButton variant="primary" :disabled="selected.length === 0" data-test="fill-missing" @click="confirmOpen = true">Fill in {{ formatNumber(requests) }} costs</UiButton>
      </template>
    </template>

    <ul class="m-0 flex list-disc flex-col gap-1.5 pl-5 text-small text-fg-3">
      <li>Budget limits do not count the added cost in the current period, so no key is stopped for earlier use. The budget pages do show it.</li>
      <li>Live audio sessions, and months that are only kept as monthly totals, are not included.</li>
      <li>Requests from before version 0.16.0 have no cache-write or audio tokens or image counts recorded, so their cost can be too low.</li>
    </ul>
    <p class="m-0 flex items-start gap-2 text-small text-fg-3">
      <AppIcon name="info" :size="16" class="mt-px shrink-0" />
      What you fill in is recorded in the audit log.
    </p>
  </div>

  <ConfirmDialog v-model:open="confirmOpen" title="Fill in the missing costs?" :consequence="consequence" confirm-label="Fill in costs" :action="fill" />
</template>
