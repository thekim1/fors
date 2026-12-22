<script setup lang="ts">
import { computed } from 'vue'
import type { Impact, ImpactUse } from '@/api/types'
import { formatNumber } from '@/utils/format'
import { plural } from '@/utils/labels'
import UseLink from '../shared/UseLink.vue'

/** What uses a model or a provider's models: routes, routing rules, keys and recent requests, each with a link. */
const props = defineProps<{
  impact: Impact
  /** Say which routes and rules stop without it (disabling, draining); otherwise only what uses it. */
  showStops?: boolean
}>()

const uses = computed(() => [
  ...props.impact.routes.map((u) => ({ ...u, kind: 'route' as const, label: 'Route' })),
  ...props.impact.routingRules.map((u) => ({ ...u, kind: 'rule' as const, label: 'Routing rule' })),
])
const stopping = computed(() => (props.showStops ? uses.value.filter((u) => u.stops) : []))
const others = computed(() => (props.showStops ? uses.value.filter((u) => !u.stops) : uses.value))
const moreKeys = computed(() => props.impact.keyCount - props.impact.keys.length)

function note(u: ImpactUse): string {
  if (!u.isEnabled) return ' (off)'
  if (!u.works) return ' (has no working target already)'
  if (props.showStops) return ' (uses its other targets)'
  return u.stops ? ' (has no other working target)' : ''
}
</script>

<template>
  <div class="flex flex-col gap-3 text-small">
    <div v-if="stopping.length" class="flex flex-col gap-1">
      <p class="m-0 font-medium text-danger">Stops working: every request fails</p>
      <ul class="m-0 flex max-h-40 list-none flex-col gap-1 overflow-auto p-0">
        <li v-for="u in stopping" :key="u.id">{{ u.label }} <UseLink :id="u.id" :kind="u.kind" :name="u.name" /></li>
      </ul>
    </div>
    <div v-if="others.length" class="flex flex-col gap-1">
      <p class="m-0 font-medium text-fg">{{ showStops ? 'Also uses it' : 'Routes and routing rules' }}</p>
      <ul class="m-0 flex max-h-40 list-none flex-col gap-1 overflow-auto p-0">
        <li v-for="u in others" :key="u.id">{{ u.label }} <UseLink :id="u.id" :kind="u.kind" :name="u.name" />{{ note(u) }}</li>
      </ul>
    </div>
    <div v-if="impact.keyCount" class="flex flex-col gap-1">
      <p class="m-0 font-medium text-fg">{{ plural(impact.keyCount, 'key') }} limited to it</p>
      <ul class="m-0 flex max-h-40 list-none flex-col gap-1 overflow-auto p-0">
        <li v-for="k in impact.keys" :key="k.id"><UseLink :id="k.id" kind="key" :name="k.name" />, {{ k.team }}{{ k.onlyThese ? ' (allows nothing else)' : '' }}</li>
        <li v-if="moreKeys > 0">and {{ moreKeys }} more</li>
      </ul>
    </div>
    <p class="m-0">{{ impact.requests7d ? `${formatNumber(impact.requests7d)} requests in the last 7 days.` : 'No requests in the last 7 days.' }}</p>
  </div>
</template>
