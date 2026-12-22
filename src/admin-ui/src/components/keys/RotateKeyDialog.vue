<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import type { KeyRotationMode, RotateKeyResponse, VirtualKey } from '@/api/types'
import { useFormErrors } from '@/composables/useFormErrors'
import { useAuthStore } from '@/stores/auth'
import { useKeysStore } from '@/stores/keys'
import { formatDate, formatDateTime, todayIso } from '@/utils/format'
import { OVERLAP_MS, suggestedExpiry } from '@/utils/keyExpiry'
import { dateInputToIso } from '@/utils/validation'
import AppIcon from '@/components/ui/AppIcon.vue'
import InlineError from '@/components/ui/InlineError.vue'
import TextField from '@/components/ui/TextField.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiDialog from '@/components/ui/UiDialog.vue'

const props = defineProps<{ open: boolean; keyData: VirtualKey | null }>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void; (e: 'rotated', result: RotateKeyResponse): void }>()

const keys = useKeysStore()
const auth = useAuthStore()
const mode = ref<KeyRotationMode>('Grace24Hours')
const busy = ref(false)
const { errors, formError, clear, validate, applyServerError } = useFormErrors({ expiresAt: 'rotate-expires' })
/** The new key's expiry (yyyy-mm-dd), asked for when the old key has one; '' = none. */
const expiresAt = ref('')
/** When the dialog opened: the end of an overlap counts from about now. */
const openedAt = ref(0)

/** A gateway admin sets an integration's credential key; others may rotate it, and the new key then keeps the expiry. */
const keepsExpiry = computed(() => props.keyData?.integrationRole === 'Credential' && !auth.isGatewayAdmin)

/** Until when both keys work: the old key's own expiry when that comes first. */
function overlap(value: KeyRotationMode): string {
  const end = openedAt.value + OVERLAP_MS[value]
  const own = props.keyData?.expiresAt
  return own && Date.parse(own) < end
    ? `Both keys work until the old key expires, ${formatDateTime(own)}.`
    : `Both keys work until ${formatDateTime(new Date(end))}, so you can switch applications over.`
}
const options = computed<{ value: KeyRotationMode; icon: string; title: string; text: string }[]>(() => [
  { value: 'Grace24Hours', icon: 'schedule', title: 'Keep old key for 24 hours', text: overlap('Grace24Hours') },
  { value: 'Grace7Days', icon: 'date_range', title: 'Keep old key for 7 days', text: overlap('Grace7Days') },
  { value: 'RevokeImmediately', icon: 'block', title: 'Revoke old key now', text: 'Applications using the old key fail with key_revoked straight away.' },
])

watch(
  () => props.open,
  (open) => {
    if (open) {
      mode.value = 'Grace24Hours'
      openedAt.value = Date.now()
      expiresAt.value = props.keyData ? suggestedExpiry(props.keyData, openedAt.value) : ''
      clear()
    }
  },
  { immediate: true },
)

async function rotate(): Promise<void> {
  if (!props.keyData || busy.value) return
  const asked = !!props.keyData.expiresAt && !keepsExpiry.value
  const expires = dateInputToIso(expiresAt.value)
  if (!validate({ expiresAt: asked && expiresAt.value !== '' && (!expires || expiresAt.value < todayIso()) && 'Choose today or a later date.' })) return
  busy.value = true
  try {
    const result = await keys.rotate(props.keyData.id, { mode: mode.value, ...(!asked ? {} : expires ? { expiresAt: expires } : { neverExpires: true }) })
    emit('update:open', false)
    emit('rotated', result)
  } catch (e) {
    applyServerError(e)
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <UiDialog
    :open="open"
    :title="`Rotate ${keyData?.name ?? 'key'}`"
    description="Create a new secret and choose when the old one stops working."
    icon="autorenew"
    tone="accent"
    :dismissible="!busy"
    @update:open="emit('update:open', $event)"
  >
    <form id="rotate-form" class="m-0 flex flex-col gap-3" @submit.prevent="rotate">
      <fieldset class="m-0 flex min-w-0 flex-col gap-2 border-0 p-0">
        <legend class="mb-2 p-0 font-medium">When should the old key stop working?</legend>
        <label
          v-for="option in options"
          :key="option.value"
          class="flex cursor-pointer items-start gap-3 rounded-tile p-3"
          :class="mode === option.value ? 'bg-accent-soft shadow-inset-selected' : 'bg-surface shadow-inset-input'"
        >
          <input v-model="mode" type="radio" name="rotate-mode" class="mt-1" :value="option.value" />
          <span class="flex min-w-0 flex-col">
            <span class="flex items-center gap-1.5 font-medium"><AppIcon :name="option.icon" :size="18" />{{ option.title }}</span>
            <span class="text-small text-fg-2">{{ option.text }}</span>
          </span>
        </label>
      </fieldset>
      <template v-if="keyData?.expiresAt">
        <p v-if="keepsExpiry" class="m-0 text-small text-fg-2">The new key expires when the old one does, {{ formatDateTime(keyData.expiresAt) }}. Only a gateway admin can change that for an integration’s key.</p>
        <TextField
          v-else
          id="rotate-expires"
          v-model="expiresAt"
          type="date"
          short
          label="New key expires"
          :min="todayIso()"
          :error="errors.expiresAt"
          :hint="`At the end of this day. The old key expires ${formatDate(keyData.expiresAt)}; the date suggested gives the new key as long a life. Leave empty for no expiry.`"
        />
      </template>
      <p class="text-small text-fg-3">Budgets and spend carry over to the new key.</p>
      <InlineError v-if="formError" :message="formError" />
    </form>
    <template #actions>
      <UiButton :disabled="busy" @click="emit('update:open', false)">Cancel</UiButton>
      <UiButton variant="primary" type="submit" form="rotate-form" :loading="busy">Rotate key</UiButton>
    </template>
  </UiDialog>
</template>
