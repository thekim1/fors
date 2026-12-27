<script setup lang="ts">
import { computed } from 'vue'
import type { OpsProviderHealth, ProviderStatus } from '@/api/types'
import { MENU, PROVIDER_STATUS } from '@/utils/labels'
import { formatMs, formatNumber, formatRatio } from '@/utils/format'
import DataTable, { type Column } from '@/components/ui/DataTable.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import MenuButton from '@/components/ui/MenuButton.vue'

const props = defineProps<{ providers: OpsProviderHealth[] }>()
defineEmits<{ (e: 'toggle', provider: OpsProviderHealth): void }>()

/** What needs someone first, then the ones in use; the server's order (by name) within each. */
const ORDER: ProviderStatus[] = ['CircuitOpen', 'Unhealthy', 'Degraded', 'Healthy', 'NoRecentTraffic', 'Disabled']
const rows = computed(() => [...props.providers].sort((a, b) => ORDER.indexOf(a.status) - ORDER.indexOf(b.status)))

const columns: Column[] = [
  { key: 'name', label: 'Provider' },
  { key: 'status', label: 'Status (last hour)' },
  { key: 'requests', label: 'Requests (24 h)', align: 'right' },
  { key: 'providerErrors', label: 'Provider errors (24 h)', align: 'right' },
  { key: 'errors', label: 'All failed (24 h)', align: 'right' },
  { key: 'p50', label: 'First token p50', align: 'right' },
  { key: 'p95', label: 'First token p95', align: 'right' },
  { key: 'actions', label: 'Actions', hideLabel: true, align: 'right' },
]
</script>

<template>
  <DataTable :columns="columns" :rows="rows" :row-key="(p) => p.id" caption="Provider circuit state and time to first token" empty-text="No providers configured.">
    <template #cell-name="{ row }"><span class="font-medium">{{ row.name }}</span></template>
    <template #cell-status="{ row }">
      <UiBadge :tone="PROVIDER_STATUS[row.status].tone">{{ PROVIDER_STATUS[row.status].label }}</UiBadge>
      <UiBadge v-if="row.isDrained" class="ml-1.5" tone="neutral" label="Drained" />
      <p class="mt-1 max-w-72 text-small text-fg-3">{{ row.statusReason }}</p>
    </template>
    <template #cell-requests="{ row }">{{ formatNumber(row.requests24h) }}</template>
    <template #cell-providerErrors="{ row }">{{ row.requests24h === 0 ? '—' : formatRatio(row.providerErrorRate24h) }}</template>
    <template #cell-errors="{ row }">{{ row.requests24h === 0 ? '—' : formatRatio(row.errorRate24h) }}</template>
    <template #cell-p50="{ row }">
      <span v-if="row.p50FirstTokenMs !== null">{{ formatMs(row.p50FirstTokenMs) }}</span>
      <span v-else title="No streamed answers in 24 h">— <span class="sr-only">No streamed answers in 24 h</span></span>
    </template>
    <template #cell-p95="{ row }">
      <span v-if="row.p95FirstTokenMs !== null">{{ formatMs(row.p95FirstTokenMs) }}</span>
      <span v-else title="No streamed answers in 24 h">— <span class="sr-only">No streamed answers in 24 h</span></span>
    </template>
    <template #cell-actions="{ row }">
      <MenuButton
        size="sm" :label="MENU.more(row.name)"
        :items="[row.circuitState === 'Open'
          ? { key: 'close', label: 'Close circuit…', icon: 'play_arrow' }
          : { key: 'open', label: 'Open circuit…', icon: 'block', danger: true }]"
        @select="$emit('toggle', row)"
      />
    </template>
  </DataTable>
  <p class="mt-2 text-small text-fg-3">
    Status counts only failures the provider is responsible for (5xx, timeouts, broken streams, a rejected credential) in the last hour, also when a fallback then answered.
    From 10 requests, 5% or more is Degraded and 50% or more Down. <em>All failed</em> also counts client errors and cancellations. First token is how quickly the provider that answered started streaming, without fallbacks, gateway time or the length of the answer.
    A dash means the provider had no traffic in the last 24 hours.
  </p>
</template>
