<script setup lang="ts">
import { computed, nextTick, reactive, ref, watch } from 'vue'
import { useDirty } from '@/composables/useDirty'
import { DATA_PERMISSIONS, type CreateDataApiKeyResponse, type DataApiKey, type DataPermission } from '@/api/types'
import { fromStore, useEdited } from '@/composables/useEdited'
import { useFormErrors } from '@/composables/useFormErrors'
import { useDataAccessStore } from '@/stores/dataAccess'
import { DATA_PERMISSION } from '@/utils/labels'
import { dateInputToIso, expiryError, isBlank, isoToDateInput } from '@/utils/validation'
import { todayIso } from '@/utils/format'
import { toggled } from '@/utils/toggled'
import FormHelp from '@/components/help/FormHelp.vue'
import CheckField from '@/components/ui/CheckField.vue'
import FieldGroup from '@/components/ui/FieldGroup.vue'
import FormError from '@/components/shared/FormError.vue'
import TextField from '@/components/ui/TextField.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiDrawer from '@/components/ui/UiDrawer.vue'

const props = defineProps<{ open: boolean; existing?: DataApiKey | null }>()
const emit = defineEmits<{
  (e: 'update:open', value: boolean): void
  (e: 'created', result: CreateDataApiKeyResponse): void
  (e: 'saved', key: DataApiKey): void
}>()

const store = useDataAccessStore()
const ids = {
  name: 'data-key-name',
  description: 'data-key-description',
  permissions: 'data-key-permissions',
  expiresAt: 'data-key-expires',
} as const
const { errors, formError, changed, clear, validate, applyServerError } = useFormErrors(ids)

const values = reactive({ name: '', description: '', permissions: [] as DataPermission[], expiresAt: '' })
const busy = ref(false)
const isEdit = computed(() => !!props.existing)

// Closing with unsaved changes asks first (UiDrawer's `unsaved`); the form's saved state is what it opened with.
const { changes: unsaved, reset: markSaved } = useDirty(() => ({ ...values }))

const { edited, start, loadNew } = useEdited<DataApiKey>(fromStore(store), fill)
watch(
  () => props.open,
  (open) => {
    if (!open) return
    start(props.existing)
  },
  { immediate: true },
)

function fill(key: DataApiKey | null): void {
  clear()
  values.name = key?.name ?? ''
  values.description = key?.description ?? ''
  values.permissions = [...(key?.permissions ?? [])]
  values.expiresAt = isoToDateInput(key?.expiresAt)
  void nextTick(markSaved)
}

function togglePermission(permission: DataPermission, on: boolean): void {
  values.permissions = toggled(values.permissions, permission, on)
}

async function submit(): Promise<void> {
  if (busy.value) return
  const ok = validate({
    name: isBlank(values.name) && 'Name the integration that will use this key, for example “Power BI finance”.',
    permissions: values.permissions.length === 0 && 'Choose at least one kind of data.',
    expiresAt: expiryError(values.expiresAt),
  })
  if (!ok) return
  const body = {
    name: values.name.trim(),
    description: isBlank(values.description) ? null : values.description.trim(),
    permissions: DATA_PERMISSIONS.filter((p) => values.permissions.includes(p)),
    expiresAt: dateInputToIso(values.expiresAt),
  }
  busy.value = true
  try {
    if (edited.value) {
      const key = await store.update(edited.value.id, { ...body, version: edited.value.version })
      emit('update:open', false)
      emit('saved', key)
    } else {
      const result = await store.create(body)
      emit('update:open', false)
      emit('created', result)
    }
  } catch (e) {
    applyServerError(e)
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <UiDrawer :unsaved="unsaved"
    :open="open"
    wide
    :title="isEdit ? `Edit ${existing?.name ?? 'Data API key'}` : 'New Data API key'"
    mono :subtitle="existing?.prefix"
    :description="isEdit ? 'Change the key’s name, data access or expiry.' : 'Create a key for a reporting or security integration. The secret is shown once.'"
    @update:open="emit('update:open', $event)"
  >
    <form id="data-key-form" class="flex flex-col gap-8" novalidate @submit.prevent="submit">
      <FormError :message="formError" :changed="changed" :load="loadNew" />

      <FieldGroup legend="Basics">
        <TextField :id="ids.name" v-model="values.name" label="Name" autocomplete="off" :error="errors.name" hint="Names the integration in the Data API’s access log (as key:name)." />
        <TextField :id="ids.description" v-model="values.description" label="Description (optional)" :error="errors.description" hint="For example who owns the integration." />
      </FieldGroup>

      <FieldGroup legend="Data access" hint="Give each integration only the data it needs. The Data API never returns prompts, responses or secrets.">
        <div :id="ids.permissions" class="flex flex-col gap-1" tabindex="-1">
          <CheckField
            v-for="permission in DATA_PERMISSIONS"
            :key="permission"
            :label="`${DATA_PERMISSION[permission].label} (${permission})`"
            :description="DATA_PERMISSION[permission].description"
            :model-value="values.permissions.includes(permission)"
            @update:model-value="togglePermission(permission, $event)"
          />
          <span v-if="errors.permissions" class="text-small text-danger">{{ errors.permissions }}</span>
        </div>
      </FieldGroup>

      <FieldGroup legend="Expiry">
        <TextField
          :id="ids.expiresAt"
          v-model="values.expiresAt"
          type="date"
          label="Expiry date"
          :min="todayIso()"
          :error="errors.expiresAt"
          hint="The key stops working at the end of this day. Leave empty for no expiry."
        />
      </FieldGroup>
    </form>
    <template #help="{ labels }"><FormHelp path="pages/data-access.md" :anchor="isEdit ? 'change-what-a-key-may-read' : 'give-a-system-access-to-data'" :labels="labels" /></template>
    <template #footer="{ close }">
      <UiButton variant="primary" type="submit" form="data-key-form" :loading="busy">{{ isEdit ? 'Save key' : 'Create key' }}</UiButton>
      <UiButton :disabled="busy" @click="close">Cancel</UiButton>
    </template>
  </UiDrawer>
</template>
