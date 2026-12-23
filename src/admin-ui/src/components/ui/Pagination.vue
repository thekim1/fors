<script setup lang="ts">
import { COMMON, PAGINATION } from '@/utils/labels'
import { computed, nextTick, ref } from 'vue'
import { formatNumber } from '@/utils/format'
import UiButton from './UiButton.vue'

defineOptions({ name: 'UiPagination' })
const props = defineProps<{ page: number; pageSize: number; total: number; label: string }>()
const emit = defineEmits<{ (e: 'update:page', value: number): void }>()

const pageCount = computed(() => Math.max(1, Math.ceil(props.total / props.pageSize)))
const first = computed(() => (props.total === 0 ? 0 : (props.page - 1) * props.pageSize + 1))
const last = computed(() => Math.min(props.total, props.page * props.pageSize))
const nav = ref<HTMLElement | null>(null)

/**
 * The next page starts at its top: on a phone a page of rows is many screens long, and the buttons are at its end. Only after a
 * click or a tap: with the keyboard the focus stays on the button, which must stay in view.
 */
function go(page: number, event: MouseEvent): void {
  emit('update:page', page)
  if (event.detail === 0) return
  void nextTick(() => {
    const list = nav.value?.previousElementSibling
    if (list && list.getBoundingClientRect().top < 0) list.scrollIntoView({ block: 'start' })
  })
}
</script>

<template>
  <nav ref="nav" :aria-label="label" class="mt-4 flex flex-wrap items-center justify-between gap-3">
    <p class="tabular text-small text-fg-2" aria-live="polite">{{ PAGINATION.range(formatNumber(first), formatNumber(last), formatNumber(total)) }}</p>
    <div class="flex items-center gap-2">
      <UiButton size="sm" icon="chevron_left" :disabled="page <= 1" @click="go(page - 1, $event)">{{ COMMON.previous }}</UiButton>
      <span class="tabular text-small text-fg-2">{{ PAGINATION.page(page, pageCount) }}</span>
      <UiButton size="sm" icon="chevron_right" :disabled="page >= pageCount" @click="go(page + 1, $event)">{{ COMMON.next }}</UiButton>
    </div>
  </nav>
</template>
