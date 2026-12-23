<script setup lang="ts">
import { computed, ref } from 'vue'
import type { ModelOption } from '@/composables/useModelOptions'
import { RESIDENCY } from '@/utils/labels'
import { toggled } from '@/utils/toggled'
import AsyncState from '@/components/ui/AsyncState.vue'
import CheckField from '@/components/ui/CheckField.vue'
import FieldGroup from '@/components/ui/FieldGroup.vue'
import SearchField from '@/components/ui/SearchField.vue'
import { KEY_FIELDS, type KeyDraft } from './keyDraft'
import type { KeyChoices } from './useKeyChoices'

/** Which models and routes a key may use. */
const props = defineProps<{ choices: KeyChoices; error?: string }>()
const draft = defineModel<KeyDraft>({ required: true })

const search = ref('')
const found = computed(() => {
  const query = search.value.trim().toLowerCase()
  return query ? props.choices.models.filter((o) => o.name.toLowerCase().includes(query)) : props.choices.models
})

function describe({ source, residencies }: ModelOption): string {
  const where = residencies.map((r) => RESIDENCY[r].label).join(', ')
  return `${source === 'route' ? 'Route' : 'Model'}${where ? ` · ${where}` : ''}`
}
</script>

<template>
  <FieldGroup legend="Models">
    <div :id="KEY_FIELDS.allowedModels" class="flex flex-col gap-2" tabindex="-1">
      <CheckField v-model="draft.allowAll" label="Allow all models" description="Includes models added later." />
      <template v-if="!draft.allowAll">
        <AsyncState :loading="choices.modelsLoading" :error="choices.modelsError" :empty="false" @retry="choices.loadModels()">
          <SearchField id="key-model-search" v-model="search" label="Search models" placeholder="Search models and routes" @keydown.enter.prevent />
          <fieldset class="m-0 flex max-h-72 min-w-0 flex-col gap-1 overflow-auto rounded-input border border-border p-2">
            <legend class="sr-only">Allowed models</legend>
            <p v-if="choices.models.length === 0" class="text-small text-fg-3">{{ choices.byProvider ? 'The selected providers have no models yet.' : 'No models are available to choose from yet.' }}</p>
            <p v-else-if="found.length === 0" class="m-0 p-1 text-small text-fg-3">No models match your search.</p>
            <CheckField
              v-for="option in found"
              :key="option.name"
              :label="option.name"
              :description="describe(option)"
              :model-value="draft.models.includes(option.name)"
              @update:model-value="draft.models = toggled(draft.models, option.name, $event)"
            />
          </fieldset>
        </AsyncState>
        <span class="text-small text-fg-2" role="status">{{ choices.chosenModels.length }} chosen{{ choices.byProvider ? '. Only models of the providers chosen under Advanced are listed' : '' }}.</span>
      </template>
      <span v-if="choices.leftOut.length" class="text-small text-warn">Left out, because the chosen providers do not have {{ choices.leftOut.length === 1 ? 'it' : 'them' }}: {{ choices.leftOut.join(', ') }}.</span>
      <span v-if="error" class="flex items-start gap-1 text-small text-danger">{{ error }}</span>
    </div>
  </FieldGroup>
</template>
