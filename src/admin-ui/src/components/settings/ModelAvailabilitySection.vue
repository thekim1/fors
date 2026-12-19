<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue'
import { api } from '@/api'
import type { ModelAvailabilityStatus } from '@/api/types'
import { useUiStore } from '@/stores/ui'
import { formatDateTime, formatNumber } from '@/utils/format'
import { problemMessage } from '@/utils/problem'
import AppIcon from '@/components/ui/AppIcon.vue'
import AsyncState from '@/components/ui/AsyncState.vue'
import InlineError from '@/components/ui/InlineError.vue'
import UiButton from '@/components/ui/UiButton.vue'

const ui = useUiStore()
const status = ref<ModelAvailabilityStatus | null>(null)
const loading = ref(true)
const loadError = ref<unknown>(null)
const runError = ref<unknown>(null)
const starting = ref(false)
let poll: ReturnType<typeof setTimeout> | undefined

async function load(): Promise<void> {
  loading.value = true
  loadError.value = null
  try {
    status.value = await api.settings.modelAvailability()
  } catch (e) {
    loadError.value = e
  } finally {
    loading.value = false
  }
}

// A run starts in the background; check every few seconds until it has finished (at most two minutes).
function watchRun(since: string | null, tries = 40): void {
  clearTimeout(poll)
  if (tries === 0) return
  poll = setTimeout(async () => {
    try {
      status.value = await api.settings.modelAvailability()
      if (!status.value.running && status.value.lastRunAt !== since) {
        ui.notify(status.value.error ? 'Model availability check failed' : 'Model lists checked')
        return
      }
    } catch {
      // The next look at the page shows the state.
    }
    watchRun(since, tries - 1)
  }, 3000)
}

async function runNow(): Promise<void> {
  runError.value = null
  starting.value = true
  const since = status.value?.lastRunAt ?? null
  try {
    status.value = { ...(await api.settings.runModelAvailability()), running: true }
    watchRun(since)
  } catch (e) {
    runError.value = e
  } finally {
    starting.value = false
  }
}

onMounted(load)
onBeforeUnmount(() => clearTimeout(poll))
</script>

<template>
  <AsyncState :loading="loading" :error="loadError" :empty="!status" @retry="load">
    <div v-if="status" class="flex flex-col items-start gap-3 text-fg-2">
      <p class="m-0">
        Providers retire models. Once a night the admin API reads every provider's model list, as <em>Discover models</em> does, and flags the
        models a provider no longer lists. They are shown on the Overview and under Providers &amp; models, with the routes and routing rules
        they affect. Nothing is deleted; a model is disabled only for providers with <em>Disable models the provider no longer offers</em> on,
        and only while its routes keep another working target. A list that cannot be read, or is empty, flags nothing.
      </p>
      <template v-if="status.enabled">
        <p class="m-0">
          <template v-if="status.running">Checking now…</template>
          <template v-else-if="status.lastRunAt">
            Last checked {{ formatDateTime(status.lastRunAt) }}:
            <template v-if="status.error"><span class="text-danger">{{ status.error }}</span> No model changed.</template>
            <template v-else>
              {{ formatNumber(status.checked) }} providers listed, {{ formatNumber(status.failed) }} could not be read,
              {{ formatNumber(status.newlyUnlisted) }} models newly not offered, {{ formatNumber(status.disabled) }} disabled.
            </template>
          </template>
          <template v-else>Not checked yet.</template>
          <template v-if="status.nextRunAt && !status.running"> Next check {{ formatDateTime(status.nextRunAt) }}.</template>
        </p>
        <InlineError v-if="runError" :message="problemMessage(runError)" />
        <UiButton size="sm" icon="play_arrow" :loading="starting" :disabled="status.running" @click="runNow">Check now</UiButton>
      </template>
      <p v-else class="m-0">
        Switched off: models are checked only when you run <em>Discover models</em> on a provider
        (<code class="font-mono text-small">Admin__CheckModelAvailability</code>).
      </p>
      <ul v-if="status.providers.length" class="m-0 flex w-full flex-col divide-y divide-border rounded-input border border-border p-0" aria-label="Last check per provider">
        <li v-for="p in status.providers" :key="p.id" class="flex flex-wrap items-baseline justify-between gap-2 px-3 py-2 text-small">
          <span class="font-mono">{{ p.name }}</span>
          <span v-if="p.error" class="text-danger">{{ p.error }}</span>
          <span v-else-if="p.checkedAt">Listed {{ formatDateTime(p.checkedAt) }}</span>
          <span v-else class="text-fg-3">Not checked</span>
        </li>
      </ul>
      <p class="m-0 flex items-start gap-2 text-fg-3">
        <AppIcon name="info" :size="16" class="mt-px shrink-0" />
        <span>
          Each change is in the audit log as <code class="font-mono text-small">system:model-check</code>. The run figures are those of the
          admin API instance that answered; each provider's last check is shared.
        </span>
      </p>
    </div>
  </AsyncState>
</template>
