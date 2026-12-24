<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { RouterLink } from 'vue-router'
import { api } from '@/api'
import { problemMessage } from '@/utils/problem'
import type { AlertSettings, AlertTest } from '@/api/types'
import { DOCS } from '@/utils/labels'
import AppIcon from '@/components/ui/AppIcon.vue'
import AsyncState from '@/components/ui/AsyncState.vue'
import InlineError from '@/components/ui/InlineError.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'

const settings = ref<AlertSettings | null>(null)
const loading = ref(true)
const loadError = ref<unknown>(null)
const sending = ref(false)
const result = ref<AlertTest | null>(null)
const testError = ref<unknown>(null)

const FORMATS = { Json: 'On, as JSON', Teams: 'On, to Teams', Slack: 'On, to Slack' } as const
const status = computed(() => {
  const s = settings.value
  if (!s || s.configured === null) return { tone: 'warn' as const, label: 'Unknown: the gateway did not answer' }
  return s.configured ? { tone: 'ok' as const, label: FORMATS[s.format ?? 'Json'] } : { tone: 'neutral' as const, label: 'Off' }
})
const refusal = computed(() => {
  if (!result.value || result.value.delivered) return null
  return result.value.statusCode === null
    ? 'The receiver did not answer within 5 seconds. Check the address, and that the gateway may reach it through the firewall.'
    : `The receiver refused the test alert (HTTP ${result.value.statusCode}). Check that the address is still valid and that the format is right.`
})

async function load(): Promise<void> {
  loading.value = true
  loadError.value = null
  try {
    settings.value = await api.settings.alerts()
  } catch (e) {
    loadError.value = e
  } finally {
    loading.value = false
  }
}

async function sendTest(): Promise<void> {
  sending.value = true
  result.value = null
  testError.value = null
  try {
    result.value = await api.settings.sendTestAlert()
  } catch (e) {
    testError.value = e
  } finally {
    sending.value = false
  }
}

onMounted(load)
</script>

<template>
  <AsyncState :loading="loading" :error="loadError" :empty="!settings" @retry="load">
    <div class="flex flex-col items-start gap-4 text-fg-2">
      <UiBadge :tone="status.tone" :label="status.label" />
      <div>
        <p class="m-0">The gateway sends an alert when:</p>
        <ul class="mb-0 mt-2 flex list-disc flex-col gap-1.5 pl-5">
          <li>a budget passes one of its thresholds, set under <RouterLink :to="{ name: 'budgets' }" class="text-accent-ink underline">Budgets &amp; alerts</RouterLink></li>
          <li>a provider rejects its credential or is out of credit, at most once a day for each provider and cause</li>
        </ul>
        <p class="mb-0 mt-2">For email, and for more than these two, see <RouterLink :to="{ name: 'settings', params: { section: 'email' } }" class="text-accent-ink underline">Email notifications</RouterLink>.</p>
      </div>
      <p class="m-0">
        Where they go is set where Fors is deployed, with <code class="font-mono text-small">FORS_ALERT_WEBHOOK_URL</code> and
        <code class="font-mono text-small">FORS_ALERT_WEBHOOK_FORMAT</code>. The address can hold a secret, so it is not shown here.
        <a class="inline-flex min-h-6 items-center text-accent-ink underline max-md:min-h-11" :href="DOCS.alerts" target="_blank" rel="noopener">How to set up Teams or Slack<AppIcon name="open_in_new" :size="14" class="ml-1" /><span class="sr-only"> (opens in a new tab)</span></a>
      </p>

      <template v-if="settings?.configured">
        <UiButton variant="primary" :loading="sending" data-test="send-test-alert" @click="sendTest">Send test alert</UiButton>
        <p v-if="result?.delivered" class="m-0" role="status">The receiver accepted the test alert. Check that the message arrived.</p>
        <InlineError v-else-if="refusal" :message="refusal" />
        <InlineError v-else-if="testError" :message="problemMessage(testError)" />
      </template>
      <UiButton v-else-if="settings?.configured === null" @click="load">Try again</UiButton>
    </div>
  </AsyncState>
</template>
