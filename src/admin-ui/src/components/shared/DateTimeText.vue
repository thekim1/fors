<script setup lang="ts">
import { formatDate, formatTime } from '@/utils/format'

/** An instant in a table cell. It breaks only between the date and the time: two lines at most, however narrow the column. */
defineProps<{ value: string; seconds?: boolean }>()
</script>

<template>
  <span class="tabular"><span class="whitespace-nowrap">{{ formatDate(value) }},</span> <span class="whitespace-nowrap">{{ formatTime(value, seconds) }}</span></span>
</template>
