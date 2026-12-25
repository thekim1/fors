<script setup lang="ts">
import { ref, watch } from 'vue'
import { useBrandingStore } from '@/stores/branding'
import { FORS_MARK } from './forsMark'

/** The console's logo: the organisation's own when a gateway admin has set one, otherwise Fors's mark. Decorative. */
const props = withDefaults(defineProps<{ size?: 'sm' | 'md' | 'lg' }>(), { size: 'md' })
const branding = useBrandingStore()
const failed = ref(false)
watch(
  () => branding.logoUrl,
  () => (failed.value = false),
)
const box = { sm: 'h-6 w-6', md: 'h-9 w-9', lg: 'h-11 w-11' }[props.size]
</script>

<template>
  <img v-if="branding.logoUrl && !failed" :src="branding.logoUrl" alt="" :class="box" class="shrink-0 rounded-control object-contain" @error="failed = true" />
  <!-- No colour of its own: it follows the text around it, also in the system's high-contrast colours. -->
  <svg v-else viewBox="0 0 64 64" :class="box" class="shrink-0" fill="currentColor" aria-hidden="true"><path :d="FORS_MARK" /></svg>
</template>
