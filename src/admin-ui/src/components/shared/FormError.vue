<script setup lang="ts">
import { nextTick, ref } from 'vue'
import type { ChangedProblem } from '@/api/types'
import { useUiStore } from '@/stores/ui'
import { problemMessage } from '@/utils/problem'
import InlineError from '../ui/InlineError.vue'
import UiButton from '../ui/UiButton.vue'

/**
 * Why a form was not saved; nothing without a message. When somebody else changed the item meanwhile (`changed`), what was typed
 * stays until the user chooses to `load` the new values. The slot holds links to what stands in the way.
 */
const props = defineProps<{ message: string | null; changed?: ChangedProblem | null; load?: () => Promise<void> }>()

const ui = useUiStore()
const notice = ref<HTMLElement | null>(null)
const loading = ref(false)
const failed = ref<string | null>(null)

async function loadNew(): Promise<void> {
  loading.value = true
  failed.value = null
  const form = notice.value?.closest('form')
  try {
    await props.load?.()
    ui.notify('New values loaded')
    // The button that had the focus is gone with the notice.
    await nextTick()
    form?.querySelector<HTMLElement>(':is(input, select, textarea):not(:disabled)')?.focus()
  } catch (e) {
    failed.value = problemMessage(e)
  } finally {
    loading.value = false
  }
}
</script>

<template>
  <InlineError v-if="message" :message="message" :tone="changed ? 'warn' : 'danger'">
    <template v-if="changed && load">
      <p ref="notice">To save your change, load the new values and make it again. Loading them replaces what you entered.</p>
      <p v-if="failed" class="mt-1 text-danger">{{ failed }}</p>
      <UiButton class="mt-2" size="sm" :loading="loading" data-test="load-new" @click="loadNew">Load the new values</UiButton>
    </template>
    <slot />
  </InlineError>
</template>
