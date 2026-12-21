<script setup lang="ts">
import { computed } from 'vue'

/** A link to a route, routing rule or key from a form or dialog. It opens a new tab, so nothing unsaved is lost. */
const props = defineProps<{ kind: 'route' | 'rule' | 'key'; id: string; name: string }>()
const href = computed(() =>
  props.kind === 'route' ? `/routes/${encodeURIComponent(props.name)}` : props.kind === 'rule' ? `/routing-rules/${props.id}` : `/keys?q=${encodeURIComponent(props.name)}`,
)
</script>

<template>
  <a :href="href" target="_blank" rel="noopener" class="break-words underline" :class="{ 'font-mono': kind === 'route' }">{{ name }}<span class="sr-only"> (opens in a new tab)</span></a>
</template>
