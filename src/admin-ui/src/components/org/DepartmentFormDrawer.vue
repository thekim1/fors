<script setup lang="ts">
import { nextTick, ref, watch } from 'vue'
import { useDirty } from '@/composables/useDirty'
import type { Department } from '@/api/types'
import { fromStore, useEdited } from '@/composables/useEdited'
import { useFormErrors } from '@/composables/useFormErrors'
import { useDepartmentsStore } from '@/stores/departments'
import { useUiStore } from '@/stores/ui'
import FormHelp from '@/components/help/FormHelp.vue'
import CheckField from '../ui/CheckField.vue'
import FormError from '../shared/FormError.vue'
import TextAreaField from '../ui/TextAreaField.vue'
import TextField from '../ui/TextField.vue'
import UiButton from '../ui/UiButton.vue'
import UiDrawer from '../ui/UiDrawer.vue'

const props = defineProps<{ open: boolean; department: Department | null }>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void; (e: 'saved', department: Department): void }>()

const departments = useDepartmentsStore()
const ui = useUiStore()
const { errors, formError, changed, clear, validate, applyServerError } = useFormErrors({
  name: 'dept-name',
  costCenterCode: 'dept-code',
  memberGroups: 'dept-groups',
})

const name = ref('')
const costCenterCode = ref('')
const isActive = ref(true)
/** One group per line. */
const memberGroups = ref('')
const busy = ref(false)

// Closing with unsaved changes asks first (UiDrawer's `unsaved`); the form's saved state is what it opened with.
const { changes: unsaved, reset: markSaved } = useDirty(() => ({ name: name.value, costCenterCode: costCenterCode.value, isActive: isActive.value, memberGroups: memberGroups.value }))

const { edited, start, loadNew } = useEdited<Department>(fromStore(departments), fill)
watch(
  () => props.open,
  (open) => {
    if (!open) return
    start(props.department)
  },
  { immediate: true },
)

function fill(department: Department | null): void {
  clear()
  name.value = department?.name ?? ''
  costCenterCode.value = department?.costCenterCode ?? ''
  isActive.value = department?.isActive ?? true
  memberGroups.value = (department?.memberGroups ?? []).join('\n')
  void nextTick(markSaved)
}

async function submit(): Promise<void> {
  if (busy.value) return
  const groups = memberGroups.value.split('\n').map((g) => g.trim()).filter(Boolean)
  const ok = validate({
    name: !name.value.trim() && 'Give the department a name.',
    costCenterCode: !costCenterCode.value.trim() && 'Enter the cost center code (ansvarskod).',
    memberGroups:
      (groups.length > 50 && 'Enter at most 50 groups.') || (groups.some((g) => g.length > 256) && 'A group is at most 256 characters.'),
  })
  if (!ok) return
  busy.value = true
  try {
    const body = { name: name.value.trim(), costCenterCode: costCenterCode.value.trim(), memberGroups: groups }
    const saved = edited.value
      ? await departments.update(edited.value.id, { ...body, isActive: isActive.value, version: edited.value.version })
      : await departments.create(body)
    ui.notify(props.department ? 'Department saved' : 'Department created')
    emit('saved', saved)
    emit('update:open', false)
  } catch (e) {
    applyServerError(e)
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <UiDrawer :unsaved="unsaved" :open="open" :title="department ? 'Edit department' : 'New department'" @update:open="emit('update:open', $event)">
    <form id="department-form" class="flex flex-col gap-5" novalidate @submit.prevent="submit">
      <FormError :message="formError" :changed="changed" :load="loadNew" />
      <TextField id="dept-name" v-model="name" label="Name" :error="errors.name" hint="Use the official name of the department." />
      <TextField id="dept-code" v-model="costCenterCode" label="Cost center" mono :error="errors.costCenterCode" hint="The ansvarskod that costs are charged to." />
      <TextAreaField
        id="dept-groups"
        v-model="memberGroups"
        label="Member groups (optional)"
        mono
        :error="errors.memberGroups"
        hint="One per line, as the identity provider's group claim has them: Entra object ids, AD FS or Keycloak group names. A user in one of them sees this department after their next sign-in. A group never gives a role."
      />
      <CheckField v-if="department" v-model="isActive" label="Active" description="Turn off to retire this department." />
    </form>
    <template #help="{ labels }"><FormHelp path="pages/organisation.md" :anchor="department ? 'change-a-department' : 'add-a-department'" :labels="labels" /></template>
    <template #footer="{ close }">
      <UiButton variant="primary" type="submit" form="department-form" :loading="busy">{{ department ? 'Save changes' : 'Create department' }}</UiButton>
      <UiButton @click="close">Cancel</UiButton>
    </template>
  </UiDrawer>
</template>
