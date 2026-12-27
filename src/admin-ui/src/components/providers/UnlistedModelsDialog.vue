<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { api } from '@/api'
import type { UnlistedModel } from '@/api/types'
import { useModelsStore } from '@/stores/models'
import { problemMessage } from '@/utils/problem'
import InlineError from '../ui/InlineError.vue'
import UiButton from '../ui/UiButton.vue'
import UiDialog from '../ui/UiDialog.vue'
import UnlistedModelsList from './UnlistedModelsList.vue'

/**
 * Review of the models providers no longer list, as the last Discover models or the daily check recorded them; it does not
 * call the providers. With a provider id, only that provider's models.
 */
const props = defineProps<{ open: boolean; providerId?: string | null }>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void; (e: 'changed'): void }>()

const models = useModelsStore()
const items = ref<UnlistedModel[] | null>(null)
const loading = ref(false)
const error = ref<unknown>(null)

const providerName = computed(() => items.value?.[0]?.providerName)

async function load(): Promise<void> {
  loading.value = true
  error.value = null
  try {
    const [all] = await Promise.all([api.models.unlisted(), models.load()])
    items.value = props.providerId ? all.filter((m) => m.providerId === props.providerId) : all
  } catch (e) {
    error.value = e
  } finally {
    loading.value = false
  }
}

async function changed(): Promise<void> {
  await load()
  emit('changed')
}

watch(
  () => props.open,
  (open) => {
    if (open) void load()
  },
  { immediate: true },
)
</script>

<template>
  <UiDialog
    wide
    :open="open"
    title="Models no longer offered"
    :description="providerId && providerName
      ? `Models ${providerName} no longer lists, as found by the last check.`
      : 'Models their provider no longer lists, as found by the last check of each provider.'"
    @update:open="emit('update:open', $event)"
  >
    <div v-if="loading && !items" class="text-fg-2" role="status">Loading…</div>
    <InlineError v-if="error" :message="problemMessage(error)" />
    <template v-if="items">
      <p v-if="items.length === 0" class="text-fg-2">Every model is offered by its provider.</p>
      <template v-else>
        <p class="m-0 text-small text-fg-2">
          Requests to a model that is gone fail at the provider; a route tries its next target first. Disable or replace a model, or keep it as it is if
          the provider still serves it. Run <em>Discover models</em> on the provider to check again now.
        </p>
        <UnlistedModelsList :items="items" @changed="changed" />
      </template>
    </template>
    <template #actions>
      <UiButton @click="emit('update:open', false)">Close</UiButton>
    </template>
  </UiDialog>
</template>
