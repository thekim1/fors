<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import type { DiscoveredModel } from '@/api/types'
import { MODEL_FEATURES, featureLabel } from '@/utils/labels'
import { problemMessage } from '@/utils/problem'
import InlineError from '../ui/InlineError.vue'
import TextField from '../ui/TextField.vue'
import ToggleChip from '../ui/ToggleChip.vue'
import UiButton from '../ui/UiButton.vue'
import { priceInputs } from './discoveredModels'
import type { DiscoveredModels } from './useDiscoveredModels'

/** The capabilities and price of a model in *Discover models*: saved at once for an added model, else used when it is added. */
const props = defineProps<{ model: DiscoveredModel; list: DiscoveredModels; suggestedFrom: string | null; updating: boolean }>()

const draft = computed(() => props.list.draftOf(props.model))
const errors = computed(() => props.list.priceErrors[props.model.id])
const featureChoices = computed(() => [...new Set([...MODEL_FEATURES, ...props.model.features, ...draft.value.features])])
const prices = computed(() => priceInputs(props.model, props.list.priceOf(props.model)))
/** An added model whose price follows models.dev: its price is not edited here. */
const followsList = computed(() => props.list.savedAs(props.model)?.priceMode === 'List')

const saving = ref(false)
const saved = ref(false)
const error = ref<unknown>(null)
// Updating the model from the provider is a new attempt: why the last save failed no longer applies.
watch(() => props.updating, () => (error.value = null))

async function save(): Promise<void> {
  saving.value = true
  saved.value = false
  error.value = null
  try {
    saved.value = await props.list.saveEdits(props.model)
  } catch (e) {
    error.value = e
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <div class="flex flex-col gap-4 bg-surface-2 px-4 py-4">
    <fieldset class="m-0 flex min-w-0 flex-col gap-2 border-0 p-0">
      <legend class="mb-1 text-small font-medium">Capabilities</legend>
      <div class="flex flex-wrap gap-2">
        <ToggleChip v-for="f in featureChoices" :key="f" :label="featureLabel(f)" :model-value="draft.features.includes(f)" @update:model-value="list.setFeature(model, f, $event)" />
      </div>
    </fieldset>
    <p v-if="followsList" class="m-0 text-small text-fg-2">
      The price follows the provider's list and is updated daily. To set your own, turn off <em>Price from the provider's list</em> in the model.
    </p>
    <fieldset v-else class="m-0 flex min-w-0 flex-col gap-2 border-0 p-0">
      <legend class="mb-1 text-small font-medium">Price (USD per 1M tokens)</legend>
      <div class="grid gap-3 sm:grid-cols-3">
        <TextField
          v-for="p in prices"
          :key="p.key"
          :model-value="draft.price[p.key]"
          :label="p.label"
          :hint="p.hint"
          inputmode="decimal"
          :error="errors?.[p.key]"
          @update:model-value="list.setPrice(model, p.key, $event)"
        />
      </div>
      <p v-if="suggestedFrom" class="text-caption text-fg-3">Suggested from {{ suggestedFrom }}.</p>
      <p v-if="model.alreadyAdded" class="text-caption text-fg-3">A changed price is added as a new price from now. Earlier requests keep their old price.</p>
      <p v-else class="text-caption text-fg-3">Leave empty to add the model without a price. Enter 0 for a free model.</p>
    </fieldset>
    <InlineError v-if="error" :message="problemMessage(error)" />
    <div v-if="model.alreadyAdded" class="flex items-center justify-end gap-3">
      <span v-if="saved" class="text-small text-ok" role="status">Saved.</span>
      <UiButton variant="primary" size="sm" :loading="saving" @click="save">Save changes</UiButton>
    </div>
    <p v-else class="text-caption text-fg-3">These changes are used when you add this model.</p>
  </div>
</template>
