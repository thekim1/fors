<script setup lang="ts">
import { ATTACHMENT_POLICIES, CONTENT_GUARD_POLICIES, DATA_RESIDENCIES, PII_POLICIES, type IntegrationRole } from '@/api/types'
import { useProvidersStore } from '@/stores/providers'
import { ATTACHMENT_HINT, ATTACHMENT_LABEL, ATTACHMENT_LIMIT_NOTE, CONTENT_GUARD_HINT, CONTENT_GUARD_LABEL, CREDENTIAL_RESIDENCY_HINT, PII_HINT, PII_LABEL, PROVIDER_STORAGE_HINT, PROVIDER_TOOLS_HINT, REQUIRE_MAX_RESIDENCY_HINT, RESIDENCY } from '@/utils/labels'
import { toggled } from '@/utils/toggled'
import AddressListField from '@/components/shared/AddressListField.vue'
import AppIcon from '@/components/ui/AppIcon.vue'
import AsyncState from '@/components/ui/AsyncState.vue'
import CheckField from '@/components/ui/CheckField.vue'
import FieldGroup from '@/components/ui/FieldGroup.vue'
import SegmentedControl from '@/components/ui/SegmentedControl.vue'
import ToggleChip from '@/components/ui/ToggleChip.vue'
import { KEY_FIELDS, type KeyDraft, type KeyErrors } from './keyDraft'
import type { KeyChoices } from './useKeyChoices'

/** Where a key's requests may go, what they may contain and from which addresses they may come. */
defineProps<{ choices: KeyChoices; role: IntegrationRole; errors: KeyErrors }>()
const draft = defineModel<KeyDraft>({ required: true })
const providers = useProvidersStore()

const piiOptions = PII_POLICIES.map((p) => ({ value: p, label: PII_LABEL[p] }))
const guardOptions = CONTENT_GUARD_POLICIES.map((p) => ({ value: p, label: CONTENT_GUARD_LABEL[p] }))
const attachmentOptions = ATTACHMENT_POLICIES.map((p) => ({ value: p, label: ATTACHMENT_LABEL[p] }))
</script>

<template>
  <FieldGroup legend="Access">
    <div :id="KEY_FIELDS.allowedResidencies" class="flex flex-col gap-1.5" tabindex="-1">
      <span id="key-residency-label" class="font-medium">Data residency</span>
      <div class="flex flex-wrap gap-2" role="group" aria-labelledby="key-residency-label">
        <ToggleChip
          v-for="r in DATA_RESIDENCIES"
          :key="r"
          :label="RESIDENCY[r].label"
          :glyph="RESIDENCY[r].glyph"
          :model-value="draft.residencies.includes(r)"
          @update:model-value="draft.residencies = toggled(draft.residencies, r, $event)"
        />
      </div>
      <span class="text-small text-fg-3">{{ draft.residencies.length === 0 ? 'No selection means any residency.' : 'Requests only reach providers in the selected locations.' }}</span>
      <span v-if="role === 'Credential'" class="text-small text-fg-2">{{ CREDENTIAL_RESIDENCY_HINT }}</span>
      <span v-if="errors.allowedResidencies" class="text-small text-danger">{{ errors.allowedResidencies }}</span>
      <CheckField v-model="draft.requireMaxResidency" label="Require residency header" :description="REQUIRE_MAX_RESIDENCY_HINT" />
    </div>

    <div :id="KEY_FIELDS.piiPolicy" class="flex flex-col gap-1.5" tabindex="-1">
      <span class="font-medium">PII policy</span>
      <SegmentedControl
        v-model="draft.piiPolicy"
        mode="radio"
        label="PII policy"
        :options="piiOptions"
      />
      <span class="text-small text-fg-2">{{ PII_HINT[draft.piiPolicy] }}</span>
      <span v-if="errors.piiPolicy" class="text-small text-danger">{{ errors.piiPolicy }}</span>
    </div>

    <div class="flex flex-col gap-1.5">
      <span class="font-medium">Content guard</span>
      <SegmentedControl v-model="draft.contentGuardPolicy" mode="radio" label="Content guard" :options="guardOptions" />
      <span class="text-small text-fg-2">{{ CONTENT_GUARD_HINT[draft.contentGuardPolicy] }}</span>
    </div>

    <div :id="KEY_FIELDS.attachmentPolicy" class="flex flex-col gap-1.5" tabindex="-1">
      <span class="font-medium">Attached files</span>
      <SegmentedControl
        v-model="draft.attachmentPolicy"
        mode="radio"
        label="Attached files"
        :options="attachmentOptions"
      />
      <span class="text-small text-fg-2">{{ ATTACHMENT_HINT[draft.attachmentPolicy] }}</span>
      <p v-if="draft.attachmentPolicy !== 'Allowed'" class="m-0 flex items-start gap-2 text-small text-fg-2">
        <AppIcon name="info" :size="18" class="mt-px shrink-0" />
        {{ ATTACHMENT_LIMIT_NOTE }}
      </p>
      <span v-if="errors.attachmentPolicy" class="text-small text-danger">{{ errors.attachmentPolicy }}</span>
    </div>

    <fieldset class="m-0 flex min-w-0 flex-col gap-1.5 border-0 p-0">
      <legend class="mb-1.5 p-0 font-medium">Provider features</legend>
      <CheckField v-model="draft.allowProviderTools" label="Allow provider tools" :description="PROVIDER_TOOLS_HINT" />
      <CheckField v-model="draft.allowProviderStorage" label="Allow provider storage" :description="PROVIDER_STORAGE_HINT" />
    </fieldset>

    <div v-if="choices.canPickProviders" :id="KEY_FIELDS.allowedProviders" class="flex flex-col gap-2" tabindex="-1">
      <CheckField v-model="draft.allProviders" label="Allow all providers" description="Includes providers added later." />
      <template v-if="!draft.allProviders">
        <AsyncState :loading="providers.loading" :error="providers.error" :empty="false" @retry="providers.load()">
          <fieldset class="m-0 flex min-w-0 flex-col gap-1 border-0 p-0 pl-7">
            <legend class="sr-only">Allowed providers</legend>
            <p v-if="choices.providers.length === 0" class="text-small text-fg-3">No providers are available to choose from yet.</p>
            <CheckField
              v-for="option in choices.providers"
              :key="option.name"
              :label="option.label"
              :description="option.residency ? `${option.name} · ${RESIDENCY[option.residency].label}` : option.name"
              :model-value="draft.providerNames.includes(option.name)"
              @update:model-value="draft.providerNames = toggled(draft.providerNames, option.name, $event)"
            />
          </fieldset>
        </AsyncState>
      </template>
      <span class="text-small text-fg-3">The model list only shows models of the chosen providers.</span>
      <span v-if="choices.leftOut.length" class="text-small text-warn" role="status">Left out of the chosen models, because these providers do not have them: {{ choices.leftOut.join(', ') }}.</span>
      <span v-if="errors.allowedProviders" class="flex items-start gap-1 text-small text-danger">{{ errors.allowedProviders }}</span>
    </div>

    <p v-if="role === 'Assigned'" class="m-0 text-small text-fg-3">Requests with this key come from the integration. Which addresses it may call from is set on the integration’s credential key.</p>
    <AddressListField
      v-else
      :id="KEY_FIELDS.allowedIpRanges"
      v-model="draft.addresses"
      label="Allowed client addresses (optional)"
      placeholder="203.0.113.0/24, 2001:db8::10"
      :error="errors.allowedIpRanges"
      hint="An IP address or CIDR network, then Enter; paste several at once. Leave empty to allow any address. Behind a reverse proxy this only works once a gateway admin has listed the proxy under Settings, Trusted proxies."
    />
  </FieldGroup>
</template>
