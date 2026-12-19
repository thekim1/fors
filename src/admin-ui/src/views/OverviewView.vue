<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import { api } from '@/api'
import type { UnlistedModel, UsageSummary } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import { useBudgetsStore } from '@/stores/budgets'
import { useOpsStore } from '@/stores/ops'
import { PROVIDER_STATUS, SCOPE_LABEL, plural } from '@/utils/labels'
import { formatMs, formatNumber, formatPercent, formatUsdCost, lastDaysIso, startOfMonthIso, todayIso, toIsoDate } from '@/utils/format'
import { alertSpentOf } from '@/utils/budgets'
import { requestsLink } from '@/utils/requestsLink'
import AsyncState from '@/components/ui/AsyncState.vue'
import AttentionCard from '@/components/ui/AttentionCard.vue'
import DataTable, { type Column } from '@/components/ui/DataTable.vue'
import UiMeter from '@/components/ui/UiMeter.vue'
import SummaryTile from '@/components/ui/SummaryTile.vue'
import PageHeader from '@/components/ui/PageHeader.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiCard from '@/components/ui/UiCard.vue'
import DailySpendChart from '@/components/overview/DailySpendChart.vue'

const router = useRouter()
const auth = useAuthStore()
const budgets = useBudgetsStore()
const ops = useOpsStore()

const DAY_MS = 86_400_000
const month = ref<UsageSummary | null>(null)
const daily = ref<UsageSummary | null>(null)
const last24h = ref<UsageSummary | null>(null)
const loading = ref(false)
const error = ref<unknown>(null)
/** Models their provider no longer lists (docs/model-availability.md); only Critical and Warning need attention. */
const unlisted = ref<UnlistedModel[]>([])

async function load(): Promise<void> {
  loading.value = true
  error.value = null
  const now = Date.now()
  try {
    const [m, d, h] = await Promise.all([
      api.usage.summary({ from: `${startOfMonthIso()}T00:00:00`, groupBy: 'department' }),
      api.usage.summary({ from: new Date(now - 29 * DAY_MS).toISOString(), groupBy: 'day' }),
      api.usage.summary({ from: new Date(now - DAY_MS).toISOString(), groupBy: 'day' }),
    ])
    month.value = m
    daily.value = d
    last24h.value = h
  } catch (e) {
    error.value = e
  } finally {
    loading.value = false
  }
  if (auth.canManage) {
    void budgets.load()
    void budgets.loadAlerts(false)
  }
  if (auth.isGatewayAdmin) {
    void ops.loadHealth()
    // The Overview works without it: a failure only leaves these cards out.
    api.models.unlisted().then((list) => (unlisted.value = list), () => (unlisted.value = []))
  }
}
onMounted(load)

const openAlerts = computed(() => budgets.alerts.filter((a) => !a.acknowledged))
const openCircuits = computed(() => ops.health?.providers.filter((p) => p.circuitState === 'Open') ?? [])
/** One card per provider with unlisted models that matter, providers with a model whose requests fail first. */
const unlistedProviders = computed(() => {
  const byProvider = new Map<string, UnlistedModel[]>()
  for (const m of unlisted.value.filter((x) => x.severity !== 'Notice')) byProvider.set(m.providerId, [...(byProvider.get(m.providerId) ?? []), m])
  return [...byProvider.values()]
    .map((models) => {
      const critical = models.some((m) => m.severity === 'Critical')
      const broken = [...new Set(models.flatMap((m) => [...m.routes, ...m.routingRules]).filter((u) => u.isEnabled && !u.hasWorkingTarget).map((u) => u.name))]
      const names = models.map((m) => m.publicName)
      const body = `${names.length === 1 ? names[0] + ' is' : plural(names.length, 'model') + ' are'} no longer offered by the provider.` +
        (broken.length ? ` ${broken.join(', ')} ${broken.length === 1 ? 'has' : 'have'} no working target left.` : ' Routes use their other targets.')
      return { id: models[0]!.providerId, name: models[0]!.providerName, critical, body }
    })
    .sort((a, b) => Number(b.critical) - Number(a.critical) || a.name.localeCompare(b.name))
})
const criticalUnlisted = computed(() => unlistedProviders.value.filter((p) => p.critical))
const otherUnlisted = computed(() => unlistedProviders.value.filter((p) => !p.critical))
const attentionCount = computed(() => openAlerts.value.length + openCircuits.value.length + unlistedProviders.value.length)
/** Most severe first, at most three: open circuits and failing models, then budget alerts, then models that waste a call. */
const slots = computed(() => {
  let left = 3
  const take = <T,>(list: T[]): T[] => {
    const taken = list.slice(0, Math.max(0, left))
    left -= taken.length
    return taken
  }
  return { circuits: take(openCircuits.value), critical: take(criticalUnlisted.value), alerts: take(openAlerts.value), other: take(otherUnlisted.value) }
})

const budgetPercent = computed(() => {
  const active = budgets.items.filter((b) => b.isActive && b.scope === 'Department')
  const limit = active.reduce((sum, b) => sum + b.limitUsd, 0) // token quotas have a USD limit of 0: they do not count here
  if (limit <= 0) return null
  return (active.reduce((sum, b) => sum + b.spentUsd, 0) / limit) * 100
})

// The list works in whole days: yesterday and today cover the last 24 hours.
const failedLast24h = computed(() => requestsLink({ from: toIsoDate(new Date(Date.now() - DAY_MS)), to: todayIso(), outcome: 'errors' }))
const errorRate = computed(() => {
  const total = last24h.value?.totalRequests ?? 0
  return total > 0 ? ((last24h.value?.totalErrors ?? 0) / total) * 100 : null
})
/** Rule 8: only a tile that needs action says so, in text as well as by its border. */
const budgetAttention = computed(() => {
  const used = budgetPercent.value
  if (used === null || used < 80) return null
  return used >= 100 ? 'Department budgets are used up' : 'Over 80 % of department budgets used'
})
const p95 = computed(() => {
  const values = (ops.health?.providers ?? []).map((p) => p.p95FirstTokenMs).filter((v): v is number => v !== null)
  return values.length ? Math.max(...values) : null
})
// Every day of the period, also those without spend, so a new installation does not show one bar across the whole card.
const points = computed(() => {
  // Day keys come as `yyyy-mm-dd 00:00:00`; a month before the oldest kept record as `yyyy-mm`.
  const spend = new Map<string, number>()
  for (const r of daily.value?.rows ?? []) {
    const day = r.key.slice(0, 10)
    spend.set(day, (spend.get(day) ?? 0) + r.costUsd)
  }
  const days = new Set([...lastDaysIso(30), ...spend.keys()])
  return [...days].sort().map((day) => ({ day, costUsd: spend.get(day) ?? 0 }))
})

const columns: Column[] = [
  { key: 'label', label: 'Department' },
  { key: 'requests', label: 'Requests', align: 'right' },
  { key: 'costUsd', label: 'Spend', align: 'right' },
]
const providerColumns: Column[] = [
  { key: 'name', label: 'Provider' },
  { key: 'status', label: 'Status' },
  { key: 'p95', label: 'First token p95', align: 'right' },
]
const providerRows = computed(() => ops.health?.providers.filter((p) => p.isEnabled) ?? [])
</script>

<template>
  <PageHeader title="Overview" description="Spend, traffic and anything that needs a decision." />

  <AsyncState :loading="loading" :error="error" :empty="!month" @retry="load">
    <section v-if="attentionCount > 0" aria-labelledby="attention-h" class="mb-8">
      <h2 id="attention-h" class="mb-3 text-heading">Needs attention</h2>
      <div class="grid gap-3 [grid-template-columns:repeat(auto-fit,minmax(260px,1fr))]">
        <AttentionCard
          v-for="provider in slots.circuits"
          :key="provider.id"
          kind="Circuit open"
          icon="bolt"
          tone="danger"
          :title="provider.name"
          body="Requests are not sent to this provider until the circuit closes."
          action="Open Health &amp; operations"
          @action="router.push({ name: 'ops' })"
        />
        <AttentionCard
          v-for="provider in slots.critical"
          :key="`unlisted-${provider.id}`"
          kind="Model no longer offered"
          icon="block"
          tone="danger"
          :title="provider.name"
          :body="provider.body"
          action="Review"
          @action="router.push({ name: 'providers', query: { unlisted: provider.id } })"
        />
        <AttentionCard
          v-for="alert in slots.alerts"
          :key="alert.id"
          kind="Budget alert"
          icon="payments"
          tone="warn"
          :title="alert.scopeName"
          :body="`${SCOPE_LABEL[alert.scope]} ${alert.spentTokens != null ? 'token quota' : 'budget'} passed ${alert.thresholdPercent}%: ${alertSpentOf(alert)}.`"
          action="Review"
          @action="router.push({ name: 'budgets' })"
        />
        <AttentionCard
          v-for="provider in slots.other"
          :key="`unlisted-${provider.id}`"
          kind="Model no longer offered"
          icon="block"
          tone="warn"
          :title="provider.name"
          :body="provider.body"
          action="Review"
          @action="router.push({ name: 'providers', query: { unlisted: provider.id } })"
        />
      </div>
      <p v-if="attentionCount > 3" class="mt-3 text-small text-fg-2">
        {{ plural(attentionCount - 3, 'more item') }}.
        <router-link v-if="openAlerts.length > 3" :to="{ name: 'budgets' }" class="font-medium text-accent-ink underline">See all alerts</router-link>
      </p>
    </section>

    <section aria-labelledby="figures-h" class="mb-8">
      <h2 id="figures-h" class="sr-only">Key figures</h2>
      <!-- Rule 10: two by two on a phone. -->
      <div class="grid grid-cols-2 gap-3 md:[grid-template-columns:repeat(auto-fit,minmax(220px,1fr))]" data-testid="key-figures">
        <SummaryTile
          title="Spend this month"
          :value="formatUsdCost(month?.totalCostUsd)"
          :detail="budgetPercent === null ? 'Estimate, not an invoice' : `${formatPercent(budgetPercent)} of department budgets`"
          :attention="budgetAttention"
        >
          <UiMeter v-if="budgetPercent !== null" :value="budgetPercent" label="Share of department budgets used" thin />
        </SummaryTile>
        <SummaryTile title="Requests, 24 h" :value="formatNumber(last24h?.totalRequests)" :quiet="!last24h?.totalRequests">
          <router-link v-if="(last24h?.totalErrors ?? 0) > 0" :to="failedLast24h" class="font-medium text-accent-ink underline">
            {{ formatNumber(last24h?.totalErrors) }} errors<span class="sr-only">: show the failed requests</span>
          </router-link>
          <span v-else class="text-fg-3">No errors</span>
        </SummaryTile>
        <SummaryTile
          title="Error rate, 24 h"
          :value="formatPercent(errorRate)"
          :quiet="!errorRate"
          :detail="errorRate === null ? 'No traffic in 24 h' : 'Failed requests of all requests'"
        >
          <router-link v-if="(last24h?.totalErrors ?? 0) > 0" :to="failedLast24h" class="font-medium text-accent-ink underline">Show them</router-link>
        </SummaryTile>
        <SummaryTile
          title="Provider first token p95"
          :value="formatMs(p95)"
          :quiet="p95 === null"
          :detail="auth.isGatewayAdmin ? (p95 === null ? 'No streamed answers in 24 h' : 'Slowest provider, streamed answers, 24 h') : 'Visible to gateway admins'"
        />
      </div>
    </section>

    <div class="mb-8 grid items-start gap-3 [grid-template-columns:repeat(auto-fit,minmax(min(320px,100%),1fr))]">
      <UiCard title="Daily spend" meta="Last 30 days" heading-id="daily-h">
        <DailySpendChart :points="points" />
      </UiCard>
      <UiCard v-if="auth.isGatewayAdmin" title="Providers" meta="First token p95, 24 h" heading-id="providers-h">
        <AsyncState :loading="!ops.health && !ops.healthError" :error="ops.healthError" :empty="!ops.health" @retry="ops.loadHealth">
          <DataTable
            :columns="providerColumns"
            :rows="providerRows"
            :row-key="(r) => r.id"
            caption="Provider health"
            empty-text="No providers are enabled."
          >
            <template #cell-name="{ row }"><span class="font-mono font-medium">{{ row.name }}</span></template>
            <template #cell-status="{ row }">
              <span :title="row.statusReason">
                <UiBadge :tone="PROVIDER_STATUS[row.status].tone" :label="PROVIDER_STATUS[row.status].label" />
                <span class="sr-only">. {{ row.statusReason }}</span>
              </span>
            </template>
            <template #cell-p95="{ row }">
              <span :title="row.p95FirstTokenMs === null ? 'No streamed answers in 24 h' : undefined">{{ formatMs(row.p95FirstTokenMs) }}</span>
            </template>
          </DataTable>
          <p class="mt-2 text-small text-fg-3">
            Status: provider failures in the last hour. First token: how quickly the provider that answered started streaming, over 24 h, without
            fallbacks or the length of the answer.
            <router-link :to="{ name: 'provider-stability' }" class="font-medium text-accent-ink underline">Provider stability</router-link>
          </p>
        </AsyncState>
      </UiCard>
    </div>

    <section aria-labelledby="dept-h">
      <h2 id="dept-h" class="mb-3 text-heading">Spend by department</h2>
      <DataTable
        :columns="columns"
        :rows="month?.rows ?? []"
        :row-key="(r) => r.key"
        caption="Spend by department this month"
        empty-text="No spend recorded this month."
      >
        <template #cell-label="{ row }"><span lang="sv" class="font-medium">{{ row.label }}</span></template>
        <template #cell-requests="{ row }">{{ formatNumber(row.requests) }}</template>
        <template #cell-costUsd="{ row }">{{ formatUsdCost(row.costUsd) }}</template>
      </DataTable>
    </section>
  </AsyncState>
</template>
