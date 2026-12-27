<script setup lang="ts">
import type { UsageRequest } from '@/api/types'
import { formatDateTime, formatMs, formatNumber, formatUsdCost } from '@/utils/format'
import { OUTCOME_LABEL } from '@/utils/labels'
import FormHelp from '@/components/help/FormHelp.vue'
import DetailRow from '../ui/DetailRow.vue'
import DetailSection from '../ui/DetailSection.vue'
import UiBadge from '../ui/UiBadge.vue'
import UiDrawer from '../ui/UiDrawer.vue'

/** What was recorded about one request: metadata only. */
defineProps<{ open: boolean; request: UsageRequest | null }>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void }>()
</script>

<template>
  <UiDrawer :open="open" :title="request?.keyName ?? 'Request'" mono :subtitle="request?.requestId" @update:open="emit('update:open', $event)">
    <template v-if="request">
      <DetailSection title="Request">
        <DetailRow label="Time">{{ formatDateTime(request.timestamp, true) }}</DetailRow>
        <DetailRow label="Outcome">
          <UiBadge :tone="OUTCOME_LABEL[request.outcome].tone" :label="OUTCOME_LABEL[request.outcome].label" />
          <span class="ml-2 text-fg-3">{{ request.statusCode }}</span>
        </DetailRow>
        <DetailRow label="Endpoint"><span class="font-mono">{{ request.endpoint }}</span></DetailRow>
        <DetailRow label="Streamed">{{ request.streamed ? 'Yes' : 'No' }}</DetailRow>
        <DetailRow v-if="request.errorCode" label="Error code"><span class="font-mono">{{ request.errorCode }}</span></DetailRow>
        <DetailRow v-if="request.piiCategories" label="PII found">
          <span class="font-mono">{{ request.piiCategories }}</span>
          <span v-if="request.piiActionApplied" class="ml-2 text-fg-3">{{ request.piiActionApplied }}</span>
        </DetailRow>
        <DetailRow v-if="request.guardFlags" label="Content guard"><span class="font-mono">{{ request.guardFlags }}</span></DetailRow>
      </DetailSection>
      <DetailSection title="Owner">
        <DetailRow label="Key">{{ request.keyName }} <span class="font-mono text-fg-3">{{ request.keyPrefix }}</span></DetailRow>
        <DetailRow label="Team"><span lang="sv">{{ request.teamName }}</span></DetailRow>
        <DetailRow label="Department"><span lang="sv">{{ request.departmentName }}</span></DetailRow>
      </DetailSection>
      <DetailSection title="Routing">
        <DetailRow label="Requested model"><span class="font-mono">{{ request.requestedModel }}</span></DetailRow>
        <DetailRow v-if="request.routingRuleName" label="Routing rule">{{ request.routingRuleName }}</DetailRow>
        <DetailRow v-if="request.viaKeyId" label="Made through"><span class="font-mono text-small">{{ request.viaKeyId }}</span> (the integration’s credential key)</DetailRow>
        <DetailRow v-if="request.runId" label="Run"><span class="font-mono text-small">{{ request.runId }}</span><span v-if="request.step"> · {{ request.step }}</span></DetailRow>
        <DetailRow label="Provider">{{ request.providerName ?? '—' }}</DetailRow>
        <DetailRow label="Upstream model"><span class="font-mono">{{ request.upstreamModel ?? '—' }}</span></DetailRow>
        <DetailRow label="Fallbacks">{{ formatNumber(request.fallbackCount) }}</DetailRow>
      </DetailSection>
      <DetailSection title="Cost and speed">
        <DetailRow label="Input tokens">{{ formatNumber(request.inputTokens) }}</DetailRow>
        <DetailRow label="Cached input">{{ formatNumber(request.cachedInputTokens) }}</DetailRow>
        <DetailRow v-if="request.cacheWriteInputTokens" label="Written to cache">{{ formatNumber(request.cacheWriteInputTokens) }}</DetailRow>
        <DetailRow v-if="request.audioInputTokens" label="Audio input">{{ formatNumber(request.audioInputTokens) }}</DetailRow>
        <DetailRow label="Output tokens">{{ formatNumber(request.outputTokens) }}</DetailRow>
        <DetailRow v-if="request.reasoningTokens" label="Reasoning">{{ formatNumber(request.reasoningTokens) }}</DetailRow>
        <DetailRow v-if="request.audioOutputTokens" label="Audio output">{{ formatNumber(request.audioOutputTokens) }}</DetailRow>
        <DetailRow v-if="request.images" label="Images">{{ formatNumber(request.images) }}</DetailRow>
        <DetailRow label="Cost">{{ formatUsdCost(request.costUsd) }}</DetailRow>
        <DetailRow label="Latency">{{ formatMs(request.latencyMs) }}</DetailRow>
        <DetailRow v-if="request.upstreamMs !== null" label="Provider time">{{ formatMs(request.upstreamMs) }}</DetailRow>
        <DetailRow v-if="request.upstreamMs !== null" label="Gateway overhead">{{ formatMs(Math.max(0, request.latencyMs - request.upstreamMs)) }}</DetailRow>
        <DetailRow v-if="request.timeToFirstTokenMs !== null" label="Time to first token">{{ formatMs(request.timeToFirstTokenMs) }}</DetailRow>
        <DetailRow v-if="request.providerFirstTokenMs != null" label="Provider first token">{{ formatMs(request.providerFirstTokenMs) }}</DetailRow>
      </DetailSection>
    </template>
    <template #help="{ labels }"><FormHelp path="pages/usage-requests.md" anchor="request-details" :labels="labels" /></template>
  </UiDrawer>
</template>
