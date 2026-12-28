<script setup lang="ts">
import { ref } from 'vue'
import type { HelpPlace } from '@/utils/help'
import HelpReader from './HelpReader.vue'

/** Help over a form or an item in its drawer (UiDrawer's `help`): at the section about the field someone was in, else at `anchor`. */
const props = defineProps<{ path: string; anchor?: string; labels: string[] }>()
const place = ref<HelpPlace>({ path: props.path, anchor: props.anchor, labels: props.labels, focus: true })
</script>

<template>
  <HelpReader in-form :place="place" @move="(path, anchor) => (place = { path, anchor, focus: true })" />
</template>
