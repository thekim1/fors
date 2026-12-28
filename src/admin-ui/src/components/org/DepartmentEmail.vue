<script setup lang="ts">
import { nextTick, ref, watch } from 'vue'
import { api } from '@/api'
import type { Department, DepartmentEmail } from '@/api/types'
import { useDirty } from '@/composables/useDirty'
import { useFormErrors } from '@/composables/useFormErrors'
import { useAuthStore } from '@/stores/auth'
import { useUiStore } from '@/stores/ui'
import { formatDateTime } from '@/utils/format'
import { EMAIL_FAILURE_TEXT } from '@/utils/labels'
import { splitAddresses } from '@/utils/emailAddresses'
import FormHelp from '@/components/help/FormHelp.vue'
import AsyncState from '../ui/AsyncState.vue'
import FormError from '../shared/FormError.vue'
import InlineError from '../ui/InlineError.vue'
import TextAreaField from '../ui/TextAreaField.vue'
import UiBadge from '../ui/UiBadge.vue'
import UiButton from '../ui/UiButton.vue'
import UiDrawer from '../ui/UiDrawer.vue'
import UiSwitch from '../ui/UiSwitch.vue'

/** Whether the department is emailed about its own keys and budgets, and where. For its department admins and gateway admins. */
const props = defineProps<{ department: Department }>()

const auth = useAuthStore()
const ui = useUiStore()
const { errors, formError, changed, clear, validate, applyServerError } = useFormErrors({ addresses: 'dept-email-addresses' })

const email = ref<DepartmentEmail | null>(null)
const loading = ref(false)
const loadError = ref<unknown>(null)
const open = ref(false)
const enabled = ref(false)
/** One address per line. */
const addresses = ref('')
const busy = ref(false)
const { changes: unsaved, reset: markSaved } = useDirty(() => ({ enabled: enabled.value, addresses: splitAddresses(addresses.value) }))

async function load(): Promise<void> {
  const { id } = props.department
  loading.value = true
  loadError.value = null
  email.value = null
  try {
    const loaded = await api.departments.email(id)
    if (id === props.department.id) email.value = loaded
  } catch (e) {
    if (id === props.department.id) loadError.value = e
  } finally {
    if (id === props.department.id) loading.value = false
  }
}
watch(() => props.department.id, load, { immediate: true })

function change(): void {
  clear()
  enabled.value = email.value?.enabled ?? false
  addresses.value = (email.value?.addresses ?? []).join('\n')
  open.value = true
  void nextTick(markSaved)
}

async function loadNew(): Promise<void> {
  email.value = await api.departments.email(props.department.id)
  change()
}

async function submit(): Promise<void> {
  if (busy.value) return
  const list = splitAddresses(addresses.value)
  if (!validate({ addresses: enabled.value && !list.length && 'Enter at least one email address, or turn this off.' })) return
  busy.value = true
  try {
    email.value = await api.departments.updateEmail(props.department.id, { enabled: enabled.value, addresses: list, version: email.value?.version })
    ui.notify('Email notifications saved')
    open.value = false
  } catch (e) {
    applyServerError(e)
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <section aria-labelledby="dept-email-h" class="flex flex-col gap-3" data-test="department-email">
    <div class="flex flex-wrap items-center justify-between gap-3">
      <h3 id="dept-email-h" class="text-heading">Email notifications</h3>
      <UiButton v-if="email" size="sm" icon="edit" aria-label="Change email notifications" @click="change">Change</UiButton>
    </div>
    <AsyncState :loading="loading" :error="loadError" :empty="!email" @retry="load">
      <div v-if="email" class="material flex flex-col gap-3 rounded-card p-6">
        <p class="m-0 flex flex-wrap items-center gap-2">
          <UiBadge :tone="email.enabled ? 'ok' : 'neutral'" :label="email.enabled ? 'On' : 'Off'" />
          <span class="text-small text-fg-2">When a key in this department is about to expire, or a budget passes an alert level.</span>
        </p>
        <InlineError
          v-if="email.enabled && !email.serverReady" tone="warn"
          :message="auth.isGatewayAdmin ? 'Nothing is sent yet: email notifications are off under Settings.' : 'Nothing is sent yet: a gateway admin has to turn on email notifications for Fors first.'"
        />
        <InlineError v-if="email.enabled && email.lastFailure" :message="`The last email was refused (${formatDateTime(email.lastFailureAt)}). ${EMAIL_FAILURE_TEXT[email.lastFailure]}`" />
        <ul v-if="email.addresses.length" class="m-0 flex list-none flex-wrap gap-2 p-0" aria-label="Email addresses">
          <li v-for="a in email.addresses" :key="a" class="break-all rounded-chip bg-fill-2 px-2 py-0.5 text-small">{{ a }}</li>
        </ul>
        <p v-if="email.lastSentAt" class="m-0 text-small text-fg-3">Last sent {{ formatDateTime(email.lastSentAt) }}.</p>
      </div>
    </AsyncState>

    <UiDrawer v-model:open="open" :unsaved="unsaved" title="Email notifications" :subtitle="department.name">
      <form id="department-email-form" class="flex flex-col gap-5" novalidate @submit.prevent="submit">
        <FormError :message="formError" :changed="changed" :load="loadNew" />
        <div class="flex items-start justify-between gap-4 rounded-tile bg-surface-2 p-4">
          <span class="flex flex-col">
            <span id="dept-email-on" class="font-medium">Send email notifications</span>
            <span id="dept-email-on-hint" class="text-small text-fg-3">
              When a key in this department expires within 14 days, or a budget or token quota passes an alert level. You are told once about each thing.
            </span>
          </span>
          <UiSwitch v-model="enabled" labelledby="dept-email-on" describedby="dept-email-on-hint" />
        </div>
        <TextAreaField
          id="dept-email-addresses" v-model="addresses" label="Email addresses" :rows="4" placeholder="it@example.se" :error="errors.addresses"
          hint="One per line, at most 20. Everyone sees the others. A shared mailbox keeps working when someone leaves."
        />
      </form>
      <template #help="{ labels }"><FormHelp path="pages/organisation.md" anchor="get-emails-about-a-department" :labels="labels" /></template>
      <template #footer="{ close }">
        <UiButton variant="primary" type="submit" form="department-email-form" :loading="busy">Save changes</UiButton>
        <UiButton @click="close">Cancel</UiButton>
      </template>
    </UiDrawer>
  </section>
</template>
