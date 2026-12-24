<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import type { Model, Price } from '@/api/types'
import { useModelsStore } from '@/stores/models'
import { formatDateTime, formatUsd } from '@/utils/format'
import AsyncState from '../ui/AsyncState.vue'
import DataTable, { type Column } from '../ui/DataTable.vue'
import UiButton from '../ui/UiButton.vue'
import AddPriceDialog from './AddPriceDialog.vue'
import { formatAudioPrice } from './priceDraft'

/** A saved model's price history, and adding a price that applies from now on. Read when the drawer around it opens. */
const props = defineProps<{ model: Model }>()

const models = useModelsStore()
const prices = ref<Price[]>([])
const loading = ref(false)
const error = ref<unknown>(null)
const adding = ref(false)
/** Why Add price is off: the model follows the list, as last saved. */
const followsList = computed(() => props.model.priceMode === 'List')

const columns: Column[] = [
  { key: 'from', label: 'Effective from' },
  { key: 'input', label: 'Input', align: 'right' },
  { key: 'cached', label: 'Cached', align: 'right' },
  { key: 'cacheWrite', label: 'Cache write', align: 'right' },
  { key: 'output', label: 'Output', align: 'right' },
  { key: 'audio', label: 'Audio duration', align: 'right' },
  { key: 'audioTokens', label: 'Audio tokens in / out', align: 'right' },
  { key: 'image', label: 'Image', align: 'right' },
  { key: 'page', label: 'Document page', align: 'right' },
  { key: 'megapixel', label: 'Image megapixel', align: 'right' },
  { key: 'source', label: 'Source' },
]

async function load(): Promise<void> {
  const { id } = props.model
  loading.value = true
  error.value = null
  try {
    const found = await models.prices(id)
    if (id === props.model.id) prices.value = found
  } catch (e) {
    if (id === props.model.id) error.value = e
  } finally {
    if (id === props.model.id) loading.value = false
  }
}
watch(() => props.model.id, load, { immediate: true })
</script>

<template>
  <section class="mt-8 flex flex-col gap-3 border-t border-border pt-6" aria-labelledby="model-prices">
    <div class="flex items-center justify-between gap-3">
      <h3 id="model-prices" class="text-heading">Price history</h3>
      <UiButton size="sm" icon="add" :disabled="followsList" @click="adding = true">Add price</UiButton>
    </div>
    <p v-if="followsList" class="m-0 text-small text-fg-2">
      The price follows the provider's list (<span class="font-mono">{{ model.priceListKey }}</span>) and is updated daily. To set your own, turn off
      <em>Price from the provider's list</em> and save.
    </p>
    <p v-else-if="model.priceMode === 'Unlisted'" class="m-0 text-small text-fg-2">
      Not in the provider's price list, so you set the price. If the model is added to the list, its list price takes over.
    </p>
    <p class="text-small text-fg-3">USD per 1M tokens; audio duration in USD per second, minute or hour; images in USD per picture or megapixel; document conversion in USD per page. A dash means cache writes are billed at the input price, audio tokens as text tokens, images per token, or no page/megapixel price.</p>
    <AsyncState :loading="loading" :error="error" :empty="prices.length === 0" empty-text="No price yet. Usage of this model is not costed." @retry="load">
      <DataTable :columns="columns" :rows="prices" :row-key="(p) => p.effectiveFrom" caption="Price history">
        <template #cell-from="{ row }">{{ formatDateTime(row.effectiveFrom) }}</template>
        <template #cell-input="{ row }">{{ formatUsd(row.inputPerMillionUsd) }}</template>
        <template #cell-cached="{ row }">{{ formatUsd(row.cachedInputPerMillionUsd) }}</template>
        <template #cell-cacheWrite="{ row }">{{ row.cacheWriteInputPerMillionUsd != null ? formatUsd(row.cacheWriteInputPerMillionUsd) : '—' }}</template>
        <template #cell-output="{ row }">{{ formatUsd(row.outputPerMillionUsd) }}</template>
        <template #cell-audio="{ row }">{{ row.audioPerMinuteUsd ? formatAudioPrice(row.audioPerMinuteUsd) : '—' }}</template>
        <template #cell-image="{ row }">{{ row.perImageUsd ? formatUsd(row.perImageUsd) : '—' }}</template>
        <template #cell-page="{ row }">{{ row.perPageUsd ? formatUsd(row.perPageUsd) : '—' }}</template>
        <template #cell-megapixel="{ row }">{{ row.perMegapixelUsd ? formatUsd(row.perMegapixelUsd) : '—' }}</template>
        <template #cell-source="{ row }"><span :class="row.source ? 'font-mono text-small' : ''">{{ row.source ?? 'Admin' }}</span></template>
        <template #cell-audioTokens="{ row }">
          {{ row.audioInputPerMillionUsd ? formatUsd(row.audioInputPerMillionUsd) : '—' }} / {{ row.audioOutputPerMillionUsd ? formatUsd(row.audioOutputPerMillionUsd) : '—' }}
        </template>
      </DataTable>
    </AsyncState>
    <AddPriceDialog v-model:open="adding" :model="model" @saved="load" />
  </section>
</template>
