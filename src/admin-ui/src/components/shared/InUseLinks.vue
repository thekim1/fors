<script setup lang="ts">
import type { InUseProblem } from '@/api/types'
import UseLink from './UseLink.vue'

/** Links to the routes and routing rules that a refusal names; nothing for any other problem. */
defineProps<{ problem: InUseProblem | null }>()
</script>

<template>
  <ul v-if="problem" class="m-0 mt-2 flex list-none flex-col gap-1 p-0">
    <li v-for="r in problem.routes" :key="r.id">Route <UseLink kind="route" v-bind="r" /></li>
    <li v-for="r in problem.routingRules" :key="r.id">Routing rule <UseLink kind="rule" v-bind="r" /></li>
  </ul>
</template>
