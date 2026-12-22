<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { api } from '@/api'
import type { Model, Route } from '@/api/types'
import { useModelsStore } from '@/stores/models'
import { useRoutesStore } from '@/stores/routes'
import { formatUsd } from '@/utils/format'
import { NO_PRICE } from '@/utils/labels'
import { problemMessage } from '@/utils/problem'
import FilterSelect from '../ui/FilterSelect.vue'
import InlineError from '../ui/InlineError.vue'
import UiBadge from '../ui/UiBadge.vue'
import UiButton from '../ui/UiButton.vue'
import AddPriceDialog from './AddPriceDialog.vue'

/** The steps after adding models: price, route, switch on. Each is optional and works on the saved model at once. */
const props = defineProps<{ ids: string[] }>()

const models = useModelsStore()
const routes = useRoutesStore()
onMounted(() => void routes.load())

const added = computed(() => props.ids.map((id) => models.items.find((m) => m.id === id)).filter((m): m is Model => !!m))
const pricing = ref<Model | null>(null)
const busy = ref<string | null>(null)
const failed = ref<{ id: string; error: unknown } | null>(null)
const routeChoice = ref<Record<string, string>>({})

const has = (r: Route, m: Model) => r.targets.some((t) => t.modelId === m.id)
const routesOf = (m: Model) => routes.items.filter((r) => has(r, m)).map((r) => r.name)
const routeOptions = (m: Model) => [
  { value: '', label: 'Choose a route' },
  ...routes.items.filter((r) => r.kind === m.kind && !has(r, m)).map((r) => ({ value: r.id, label: r.name })),
]

async function run(m: Model, action: () => Promise<unknown>): Promise<void> {
  if (busy.value) return
  busy.value = m.id
  failed.value = null
  try {
    await action()
  } catch (error) {
    failed.value = { id: m.id, error }
  } finally {
    busy.value = null
  }
}

/** Last, so that a route's traffic does not change before the admin orders its targets. */
const addToRoute = (m: Model) =>
  run(m, async () => {
    // As saved now: the route may have been changed since the list was read.
    const route = (await api.routes.list()).find((r) => r.id === routeChoice.value[m.id])
    if (!route) throw new Error('The route no longer exists.')
    const last = Math.max(-1, ...route.targets.map((t) => t.priority))
    await routes.update(route.id, {
      name: route.name, description: route.description, kind: route.kind, isEnabled: route.isEnabled,
      targets: [...route.targets.map(({ modelId, priority, weight }) => ({ modelId, priority, weight })), { modelId: m.id, priority: last + 1, weight: 1 }],
    })
    routeChoice.value[m.id] = ''
  })

const setEnabled = (m: Model, enabled: boolean) =>
  run(m, async () => {
    await api.models.setEnabled(m.id, enabled)
    await models.load()
  })
</script>

<template>
  <ul class="m-0 flex max-h-[480px] list-none flex-col divide-y divide-border overflow-auto rounded-input border border-border p-0">
    <li v-for="m in added" :key="m.id" class="flex flex-col gap-2 px-4 py-3" :data-test="`added-${m.name}`">
      <div class="flex flex-wrap items-center gap-2">
        <span class="break-all font-mono text-small font-medium">{{ m.name }}</span>
        <UiBadge :tone="m.isEnabled ? 'ok' : 'neutral'" :label="m.isEnabled ? 'Switched on' : 'Switched off'" />
      </div>
      <p class="m-0 text-small text-fg-2">
        Clients call it <span class="break-all font-mono">{{ m.publicName }}</span><template v-if="routesOf(m).length">, or through {{ routesOf(m).join(', ') }}</template>.
        <template v-if="m.currentPrice && (m.currentPrice.inputPerMillionUsd || m.currentPrice.outputPerMillionUsd)">Price: {{ formatUsd(m.currentPrice.inputPerMillionUsd) }} in, {{ formatUsd(m.currentPrice.outputPerMillionUsd) }} out (USD per 1M tokens).</template>
        <template v-else-if="m.currentPrice">It has a price.</template>
      </p>
      <p v-if="!m.currentPrice" class="m-0 text-small text-warn">{{ NO_PRICE }}</p>
      <div class="flex flex-wrap items-center gap-2">
        <UiButton v-if="!m.currentPrice" size="sm" @click="pricing = m">Set price<span class="sr-only"> for {{ m.name }}</span></UiButton>
        <template v-if="routeOptions(m).length > 1">
          <FilterSelect :model-value="routeChoice[m.id] ?? ''" label="Route" :options="routeOptions(m)" @update:model-value="routeChoice[m.id] = $event" />
          <UiButton size="sm" :disabled="!routeChoice[m.id]" :loading="busy === m.id" @click="addToRoute(m)">Add as last fallback<span class="sr-only">: {{ m.name }}</span></UiButton>
        </template>
        <UiButton size="sm" class="ml-auto" :loading="busy === m.id" @click="setEnabled(m, !m.isEnabled)">{{ m.isEnabled ? 'Switch off' : 'Switch on' }}<span class="sr-only"> {{ m.name }}</span></UiButton>
      </div>
      <InlineError v-if="failed?.id === m.id" :message="problemMessage(failed.error)" />
    </li>
  </ul>
  <AddPriceDialog :open="pricing !== null" :model="pricing" @update:open="pricing = null" />
</template>
