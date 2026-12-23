<script setup lang="ts">
import AppIcon from './AppIcon.vue'
import type { MenuItem } from './MenuButton.vue'

/** What one item of the ⋯ menu or its phone sheet says. A disabled item is faded, but the reason under it is not. */
withDefaults(defineProps<{ item: MenuItem; iconSize?: number }>(), { iconSize: 18 })
</script>

<template>
  <AppIcon v-if="item.icon" :name="item.icon" :size="iconSize" :class="item.disabled ? 'opacity-50' : ''" />
  <span class="min-w-0 flex-1">
    <span :class="item.disabled ? 'opacity-50' : ''">{{ item.label }}</span>
    <span v-if="item.hint" class="block text-small text-fg-2"><span class="sr-only">. </span>{{ item.hint }}</span>
  </span>
  <AppIcon v-if="item.checked" name="check" :size="iconSize" />
</template>
