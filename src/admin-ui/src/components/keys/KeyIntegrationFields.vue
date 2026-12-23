<script setup lang="ts">
import { computed } from 'vue'
import type { IntegrationRole, VirtualKey } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import { ASSIGNED_KEY_HINT, INTEGRATION_ROLE, INTEGRATION_SCOPE } from '@/utils/labels'
import { toggled } from '@/utils/toggled'
import CheckField from '@/components/ui/CheckField.vue'
import FieldGroup from '@/components/ui/FieldGroup.vue'
import SegmentedControl from '@/components/ui/SegmentedControl.vue'
import SelectField from '@/components/ui/SelectField.vue'
import { KEY_FIELDS, type KeyDraft, type KeyErrors } from './keyDraft'

/**
 * The integration a key is used through (docs/integrations.md): set on create only. Any key manager can assign a key to an integration;
 * only a gateway admin makes an integration's credential key.
 */
defineProps<{ existing?: VirtualKey | null; role: IntegrationRole; options: { value: string; label: string }[]; errors: KeyErrors }>()
const draft = defineModel<KeyDraft>({ required: true })
const auth = useAuthStore()

const roleOptions = (['Assigned', 'Credential'] as const).map((r) => ({ value: r, label: INTEGRATION_ROLE[r].label }))
const scopeChoices = computed(() => {
  const known = Object.keys(INTEGRATION_SCOPE)
  return [...known, ...draft.value.integrationScopes.filter((s) => !known.includes(s))]
})
</script>

<template>
  <FieldGroup legend="Integration">
    <template v-if="!existing">
      <SelectField
        :id="KEY_FIELDS.integrationId"
        v-model="draft.integrationId"
        label="Used through (optional)"
        :options="options"
        :error="errors.integrationId"
        hint="For a chatbot or knowledge base of another system, such as a RAG platform. Can’t be changed later."
      />
      <template v-if="draft.integrationId">
        <div v-if="auth.isGatewayAdmin" class="flex flex-col gap-1.5">
          <span class="font-medium">Role</span>
          <SegmentedControl v-model="draft.integrationRole" mode="radio" label="Role in the integration" :options="roleOptions" />
        </div>
        <span class="text-small text-fg-2">{{ INTEGRATION_ROLE[draft.integrationRole].description }}</span>
      </template>
    </template>
    <p v-else class="m-0">
      Used through <strong>{{ existing.integrationName ?? 'an integration' }}</strong> as
      {{ INTEGRATION_ROLE[role].label.toLowerCase() }} key.
      <span class="block text-small text-fg-2">{{ INTEGRATION_ROLE[role].description }}</span>
    </p>
    <p v-if="role === 'Assigned'" class="m-0 text-small text-fg-2">{{ ASSIGNED_KEY_HINT }}</p>
    <fieldset v-if="role === 'Credential' && auth.isGatewayAdmin" :id="KEY_FIELDS.integrationScopes" class="m-0 flex min-w-0 flex-col gap-1 border-0 p-0" tabindex="-1">
      <legend class="mb-1.5 p-0 font-medium">Integration access</legend>
      <CheckField
        v-for="scope in scopeChoices"
        :key="scope"
        :label="INTEGRATION_SCOPE[scope]?.label ?? scope"
        :description="INTEGRATION_SCOPE[scope]?.description ?? scope"
        :model-value="draft.integrationScopes.includes(scope)"
        @update:model-value="draft.integrationScopes = toggled(draft.integrationScopes, scope, $event)"
      />
      <span v-if="errors.integrationScopes" class="text-small text-danger">{{ errors.integrationScopes }}</span>
    </fieldset>
  </FieldGroup>
</template>
