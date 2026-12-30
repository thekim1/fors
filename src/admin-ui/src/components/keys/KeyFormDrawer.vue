<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue'
import type { CreateKeyResponse, VirtualKey } from '@/api/types'
import { useDirty } from '@/composables/useDirty'
import { api } from '@/api'
import { useEdited } from '@/composables/useEdited'
import { useFormErrors } from '@/composables/useFormErrors'
import { useAuthStore } from '@/stores/auth'
import { useIntegrationsStore } from '@/stores/integrations'
import { useKeysStore } from '@/stores/keys'
import { useTeamsStore } from '@/stores/teams'
import { todayIso } from '@/utils/format'
import RequestPolicyFields from '@/components/policy/RequestPolicyFields.vue'
import { fromPolicyDraft, type PolicyErrors } from '@/components/policy/policyDraft'
import AdvancedSection from '@/components/ui/AdvancedSection.vue'
import AppIcon from '@/components/ui/AppIcon.vue'
import AsyncState from '@/components/ui/AsyncState.vue'
import CheckField from '@/components/ui/CheckField.vue'
import FieldGroup from '@/components/ui/FieldGroup.vue'
import FormError from '@/components/shared/FormError.vue'
import SelectField from '@/components/ui/SelectField.vue'
import TextField from '@/components/ui/TextField.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiDrawer from '@/components/ui/UiDrawer.vue'
import KeyAccessFields from './KeyAccessFields.vue'
import KeyIntegrationFields from './KeyIntegrationFields.vue'
import KeyModelFields from './KeyModelFields.vue'
import { KEY_FIELDS, changedSettings, fromKeyDraft, keyErrors, roleOf, toKeyDraft, type KeyField } from './keyDraft'
import { useKeyChoices } from './useKeyChoices'

const props = defineProps<{
  open: boolean
  existing?: VirtualKey | null
  /** A new key that starts with this key's settings; never its secret. */
  copyOf?: VirtualKey | null
  /** The team a new key starts with. */
  teamId?: string | null
}>()
const emit = defineEmits<{
  (e: 'update:open', value: boolean): void
  (e: 'created', result: CreateKeyResponse): void
  (e: 'saved', key: VirtualKey): void
}>()

const keys = useKeysStore()
const auth = useAuthStore()
const teams = useTeamsStore()
const integrations = useIntegrationsStore()

const draft = ref(toKeyDraft(null))
const choices = useKeyChoices(draft)
const { errors, formError, changed, clear, validate, applyServerError } = useFormErrors(KEY_FIELDS)
const policyErrors = ref<PolicyErrors>({})
const busy = ref(false)
const isEdit = computed(() => !!props.existing)
const advancedOpen = ref(false)
const ALWAYS_SHOWN: KeyField[] = ['teamId', 'name', 'expiresAt', 'allowedModels']
const POLICY_FIELDS = { maxOutputTokens: 'key-policy-max-output', systemPrompt: 'key-policy-system-prompt', defaults: 'key-policy-defaults', overrides: 'key-policy-overrides' } as const

const integrationOptions = computed(() => [
  { value: '', label: 'No integration' },
  ...integrations.items.filter((i) => i.isActive).map((i) => ({ value: i.id, label: i.name })),
])
const integration = computed(() => integrations.items.find((i) => i.id === draft.value.integrationId) ?? null)
const role = computed(() => roleOf(draft.value, props.existing))
/** The integration a new key is the credential of. The key belongs to that integration's owner team, the only team it may belong to. */
const credentialOf = computed(() => (!isEdit.value && role.value === 'Credential' ? integration.value : null))
watch([() => draft.value.integrationRole, () => draft.value.integrationId], () => {
  if (credentialOf.value) draft.value.teamId = credentialOf.value.ownerTeamId
})
// A credential key's settings apply to every team the integration serves, so only gateway admins change it.
const lockedCredential = computed(() => isEdit.value && role.value === 'Credential' && !auth.isGatewayAdmin)

const teamOptions = computed(() => {
  const list = teams.items.map((t) => ({ value: t.id, label: `${t.departmentName} · ${t.name}` }))
  const current = props.existing
  if (current && !list.some((o) => o.value === current.teamId)) list.push({ value: current.teamId, label: `${current.departmentName} · ${current.teamName}` })
  return list
})
const advancedSummary = computed(() => changedSettings(draft.value, role.value, integration.value?.name ?? props.existing?.integrationName ?? props.copyOf?.integrationName))

// Closing with unsaved changes asks first (UiDrawer's `unsaved`); the form's saved state is what it opened with.
const { changes: unsaved, reset: markSaved } = useDirty(() => ({ ...draft.value }))

const { edited, start, loadNew } = useEdited<VirtualKey>((id) => api.keys.get(id), fill)
watch(
  () => props.open,
  (open) => {
    if (!open) return
    start(props.existing)
    advancedOpen.value = false
    void teams.load()
    if (!integrations.loaded && !integrations.loading) void integrations.load()
    choices.load()
  },
  { immediate: true },
)

function fill(key: VirtualKey | null): void {
  clear()
  policyErrors.value = {}
  draft.value = toKeyDraft(key ?? props.copyOf, !key)
  if (!key && !props.copyOf && props.teamId) draft.value.teamId = props.teamId
  void nextTick(markSaved)
}

/** A closed section cannot take the focus, and would hide what is wrong. */
function openForErrors(): void {
  if ((Object.keys(errors) as KeyField[]).some((k) => !ALWAYS_SHOWN.includes(k))) advancedOpen.value = true
}

/** Shows what is wrong and moves the focus there; the policy when the form is right, else null. */
function check() {
  const { canPickProviders, chosenModels } = choices
  const ok = validate(keyErrors(draft.value, { existing: isEdit.value, credentialOf: credentialOf.value, chosenModels, canPickProviders, assigned: role.value === 'Assigned' }))
  const { policy, errors: wrong } = fromPolicyDraft(draft.value.policy)
  policyErrors.value = wrong
  const badPolicy = (Object.keys(POLICY_FIELDS) as (keyof PolicyErrors)[]).find((k) => wrong[k])
  if (badPolicy) advancedOpen.value = true
  if (ok && badPolicy) void nextTick(() => document.getElementById(POLICY_FIELDS[badPolicy])?.focus())
  if (!ok) openForErrors()
  return ok && !badPolicy ? policy : null
}

async function submit(): Promise<void> {
  if (busy.value || lockedCredential.value) return
  const policy = check()
  if (!policy) return
  const { teamId, isEnabled, allProviders, providerNames, integrationId, integrationRole, integrationScopes } = draft.value
  const body = {
    ...fromKeyDraft(draft.value, choices.chosenModels, policy),
    // An assigned key's requests come from the integration: the form shows no addresses for it, and a copied or older list goes.
    ...(role.value === 'Assigned' ? { allowedIpRanges: [] } : {}),
    // Someone who cannot pick providers leaves them as they are; a copy must still get them, or it would allow more.
    ...(choices.canPickProviders || (!isEdit.value && props.copyOf) ? { allowedProviders: allProviders ? [] : [...providerNames] } : {}),
    ...(role.value === 'Credential' && auth.isGatewayAdmin ? { integrationScopes: [...integrationScopes] } : {}),
  }
  busy.value = true
  try {
    if (edited.value) {
      const key = await keys.update(edited.value.id, { ...body, isEnabled, version: edited.value.version })
      emit('update:open', false)
      emit('saved', key)
    } else {
      const result = await keys.create({ ...body, ...(integrationId ? { integrationId, integrationRole } : {}), teamId })
      emit('update:open', false)
      emit('created', result)
    }
  } catch (e) {
    applyServerError(e)
    openForErrors()
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <UiDrawer :unsaved="unsaved"
    :open="open"
    wide
    :title="isEdit ? `Edit ${existing?.name ?? 'key'}` : copyOf ? `Duplicate ${copyOf.name}` : 'New key'"
    mono :subtitle="existing?.prefix"
    :description="isEdit ? 'Change the key’s access and limits.' : copyOf ? 'A new key with the same settings and its own secret. Budgets are not copied.' : 'Create a key for an application. The secret is shown once; a key assigned to an integration has none.'"
    @update:open="emit('update:open', $event)"
  >
    <AsyncState :loading="teams.loading" :error="teams.error" :empty="false" @retry="teams.load()">
      <form id="key-form" class="flex flex-col gap-8" novalidate @submit.prevent="submit">
        <FormError :message="formError" :changed="changed" :load="loadNew" />
        <p v-if="lockedCredential" class="m-0 flex items-start gap-2 text-small text-fg-2" role="note">
          <AppIcon name="info" :size="18" class="mt-px shrink-0" />
          This is {{ existing?.integrationName ?? 'an integration' }}’s credential key. Only gateway admins can change it; you can rotate or revoke it.
        </p>

        <FieldGroup legend="Basics">
          <SelectField
            :id="KEY_FIELDS.teamId"
            v-model="draft.teamId"
            label="Team"
            placeholder="Select a team"
            :options="teamOptions"
            :disabled="isEdit || !!credentialOf"
            :error="errors.teamId"
            :hint="isEdit ? 'A key stays with the team that owns it.' : 'The team is billed for this key’s usage.'"
          />
          <TextField :id="KEY_FIELDS.name" v-model="draft.name" label="Name" autocomplete="off" :error="errors.name" hint="Shown in the key list and in usage reports." />
          <TextField
            :id="KEY_FIELDS.expiresAt"
            v-model="draft.expiresAt"
            type="date"
            label="Expiry date"
            :min="todayIso()"
            :error="errors.expiresAt"
            hint="The key stops working at the end of this day. Leave empty for no expiry."
          />
          <CheckField v-if="isEdit" v-model="draft.isEnabled" label="Key is enabled" description="Turn off to pause the key without revoking it." />
        </FieldGroup>

        <KeyModelFields v-model="draft" :choices="choices" :error="errors.allowedModels" />

        <AdvancedSection v-model:open="advancedOpen" :summary="advancedSummary" data-test="advanced">
          <TextField :id="KEY_FIELDS.description" v-model="draft.description" label="Description (optional)" :error="errors.description" />
          <KeyIntegrationFields v-if="existing ? !!existing.integrationId : integrationOptions.length > 1" v-model="draft" :existing="existing" :role="role" :options="integrationOptions" :errors="errors" />
          <KeyAccessFields v-model="draft" :choices="choices" :role="role" :errors="errors" />
          <FieldGroup legend="Limits" hint="Leave a field empty for no limit.">
            <div class="grid grid-cols-2 gap-4 max-md:grid-cols-1">
              <TextField :id="KEY_FIELDS.requestsPerMinute" v-model="draft.requestsPerMinute" short label="Requests per minute" inputmode="numeric" :error="errors.requestsPerMinute" />
              <TextField :id="KEY_FIELDS.tokensPerMinute" v-model="draft.tokensPerMinute" short label="Tokens per minute" inputmode="numeric" :error="errors.tokensPerMinute" />
              <TextField :id="KEY_FIELDS.maxConcurrentRequests"
                v-model="draft.maxConcurrentRequests"
                short
                label="Requests at once"
                inputmode="numeric"
                hint="Requests in progress at the same time, across all gateway instances. Protects shared on-prem servers from one busy key."
                :error="errors.maxConcurrentRequests"
              />
            </div>
          </FieldGroup>

          <RequestPolicyFields
            v-model="draft.policy"
            id-prefix="key-policy"
            :errors="policyErrors"
            hint="Optional. On top of the team's policy: what you set here wins, the rest comes from the team."
          />
        </AdvancedSection>
      </form>
    </AsyncState>
    <template #footer="{ close }">
      <UiButton variant="primary" type="submit" form="key-form" :loading="busy" :disabled="lockedCredential">{{ isEdit ? 'Save key' : 'Create key' }}</UiButton>
      <UiButton :disabled="busy" @click="close">Cancel</UiButton>
    </template>
  </UiDrawer>
</template>
