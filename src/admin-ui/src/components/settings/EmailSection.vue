<script setup lang="ts">
import { computed, nextTick, onMounted, ref, watch } from 'vue'
import { api } from '@/api'
import { isApiError } from '@/api/client'
import { NOTIFICATION_TOPICS, type ChangedProblem, type EmailSecurity, type EmailSettings, type EmailTest, type NotificationTopic } from '@/api/types'
import { useDirty } from '@/composables/useDirty'
import { useUiStore } from '@/stores/ui'
import { splitAddresses } from '@/utils/emailAddresses'
import { formatDateTime } from '@/utils/format'
import { EMAIL_FAILURE_TEXT, EMAIL_SECURITY_LABEL, NOTIFICATION_TOPIC_LABEL } from '@/utils/labels'
import { changedMessage, changedProblem, problemMessage } from '@/utils/problem'
import { parseInteger } from '@/utils/validation'
import AsyncState from '@/components/ui/AsyncState.vue'
import CheckField from '@/components/ui/CheckField.vue'
import FormError from '@/components/shared/FormError.vue'
import InlineError from '@/components/ui/InlineError.vue'
import SaveBar from '@/components/ui/SaveBar.vue'
import SelectField from '@/components/ui/SelectField.vue'
import TextAreaField from '@/components/ui/TextAreaField.vue'
import TextField from '@/components/ui/TextField.vue'
import UiButton from '@/components/ui/UiButton.vue'

const MAX_LISTS = 20
const SECURITY = (Object.keys(EMAIL_SECURITY_LABEL) as EmailSecurity[]).map((s) => ({ value: s, label: EMAIL_SECURITY_LABEL[s] }))
const USUAL_PORT: Record<EmailSecurity, string> = { StartTls: '587', Tls: '465', None: '25' }

const emit = defineEmits<{ (e: 'dirty', value: boolean): void }>()
const ui = useUiStore()

/** A list being edited: one address per line. `key` keeps its fields apart while others are removed. */
interface Draft { key: number; id: string | null; name: string; addresses: string; topics: NotificationTopic[] }
let nextKey = 0

const settings = ref<EmailSettings | null>(null)
const loading = ref(true)
const loadError = ref<unknown>(null)
const saving = ref(false)
const enabled = ref(false)
const host = ref('')
const port = ref('587')
const security = ref<EmailSecurity>('StartTls')
const userName = ref('')
/** Only what is typed now; a stored password is never here. */
const password = ref('')
const fromAddress = ref('')
const consoleUrl = ref('')
const lists = ref<Draft[]>([])
/** By field as the API names it, in lower case: `host`, `recipients[0].addresses`. */
const errors = ref<Record<string, string>>({})
const formError = ref<string | null>(null)
const changed = ref<ChangedProblem | null>(null)
const testTo = ref('')
const testing = ref(false)
const testError = ref<string | null>(null)
const result = ref<EmailTest | null>(null)

const server = computed(() => ({
  host: host.value.trim(), port: Number(port.value), security: security.value, userName: userName.value.trim() || null,
  password: password.value || null, fromAddress: fromAddress.value.trim(), consoleUrl: consoleUrl.value.trim() || null,
}))
const recipients = computed(() => lists.value.map(({ id, name, addresses, topics }) => ({
  id, name: name.trim(), addresses: splitAddresses(addresses), topics,
})))
const { changes, dirty, reset } = useDirty(() => ({ enabled: enabled.value, ...server.value, recipients: recipients.value }))
watch(dirty, (value) => emit('dirty', value))
// What a test said is about the values it was sent with.
watch([server, testTo], () => (result.value = null), { deep: true })

function show(value: EmailSettings): void {
  settings.value = value
  enabled.value = value.enabled
  host.value = value.host
  port.value = String(value.port)
  security.value = value.security
  userName.value = value.userName ?? ''
  password.value = ''
  fromAddress.value = value.fromAddress
  // Never saved: this page's own address is the right one, so it is filled in to be saved with the rest.
  consoleUrl.value = value.updatedAt ? (value.consoleUrl ?? '') : window.location.origin
  lists.value = value.recipients.map((r) => ({ key: nextKey++, id: r.id ?? null, name: r.name, addresses: r.addresses.join('\n'), topics: [...r.topics] }))
  errors.value = {}
  formError.value = null
  changed.value = null
  reset()
}

const loadNew = async (): Promise<void> => show(await api.settings.email())

async function load(): Promise<void> {
  loading.value = true
  loadError.value = null
  try {
    await loadNew()
  } catch (e) {
    loadError.value = e
  } finally {
    loading.value = false
  }
}

function chooseSecurity(value: string): void {
  if (port.value === USUAL_PORT[security.value]) port.value = USUAL_PORT[value as EmailSecurity]
  security.value = value as EmailSecurity
}

const fieldId = (key: number, field: string) => `email-list-${key}-${field}`
const errorOf = (index: number, field: string) => errors.value[`recipients[${index}].${field}`] ?? null

async function add(): Promise<void> {
  const key = nextKey++
  lists.value.push({ key, id: null, name: '', addresses: '', topics: ['Providers', 'Budgets', 'Routing', 'Models'] })
  await nextTick()
  document.getElementById(fieldId(key, 'name'))?.focus()
}

async function remove(index: number): Promise<void> {
  lists.value.splice(index, 1)
  errors.value = {} // they name lists by position
  await nextTick()
  document.getElementById('email-list-add')?.focus()
}

function toggle(list: Draft, topic: NotificationTopic, on: boolean): void {
  list.topics = NOTIFICATION_TOPICS.filter((t) => (t === topic ? on : list.topics.includes(t)))
}

/** Shows what the server refused at its field and moves there; returns the message when it belongs to none. */
async function refuse(error: unknown): Promise<string | null> {
  const fields = isApiError(error) ? Object.entries(error.fieldErrors) : []
  errors.value = Object.fromEntries(fields.map(([field, messages]) => [field.toLowerCase(), messages[0] ?? 'Check this field.']))
  await nextTick()
  const first = document.querySelector<HTMLElement>('[data-test=email-section] :is([aria-invalid=true], [data-error])')
  first?.focus()
  return first ? null : problemMessage(error)
}

/** The API takes a number: anything else would not reach it as what was typed. */
async function portIsValid(): Promise<boolean> {
  const value = parseInteger(port.value)
  if (value !== null && value >= 1 && value <= 65535) return true
  errors.value = { port: 'Enter a port from 1 to 65535.' }
  await nextTick()
  document.getElementById('email-port')?.focus()
  return false
}

async function save(): Promise<void> {
  if (!(await portIsValid())) return
  saving.value = true
  formError.value = null
  try {
    show(await api.settings.updateEmail({ enabled: enabled.value, ...server.value, recipients: recipients.value, version: settings.value?.version }))
    ui.notify('Email notifications saved')
  } catch (e) {
    changed.value = changedProblem(e)
    formError.value = changed.value ? changedMessage(changed.value) : await refuse(e)
  } finally {
    saving.value = false
  }
}

async function test(): Promise<void> {
  if (!(await portIsValid())) return
  testing.value = true
  testError.value = null
  result.value = null
  errors.value = {}
  try {
    result.value = await api.settings.sendTestEmail({ to: testTo.value.trim(), ...server.value })
  } catch (e) {
    testError.value = (await refuse(e)) ?? 'Correct the marked fields first.'
  } finally {
    testing.value = false
  }
}

const refusal = computed(() => {
  if (!result.value?.failure) return null
  return EMAIL_FAILURE_TEXT[result.value.failure] + (result.value.statusCode ? ` (SMTP ${result.value.statusCode})` : '')
})

onMounted(load)
</script>

<template>
  <AsyncState :loading="loading" :error="loadError" :empty="!settings" @retry="load">
    <div data-test="email-section">
      <div class="flex flex-col gap-3 text-fg-2">
        <p class="m-0">
          Each list gets one email with what is new under Needs attention on the Overview, within minutes, and is told once about each thing.
          Emails hold names and amounts, never prompts, answers or credentials.
        </p>
        <InlineError
          v-if="settings?.enabled && settings.lastFailure"
          :message="`The last email was not delivered to everyone (${formatDateTime(settings.lastFailureAt)}). ${EMAIL_FAILURE_TEXT[settings.lastFailure]}`"
        />
      </div>

      <form class="mt-6 flex flex-col gap-8" novalidate @submit.prevent="save">
        <CheckField v-model="enabled" label="Send email notifications" />

        <section aria-labelledby="email-lists-h">
          <h3 id="email-lists-h" class="m-0 text-body font-semibold text-fg">Who is told about what</h3>
          <p class="mb-4 mt-1 text-small text-fg-2">Use shared mailboxes rather than people’s own addresses where you can: they keep working when someone leaves.
            Departments set their own recipients under Organisation, for their own keys and budgets; that needs this to be on, with or without lists here.</p>
          <ul v-if="lists.length" class="mb-4 flex list-none flex-col gap-4 p-0">
            <li v-for="(l, i) in lists" :key="l.key" data-test="email-list">
              <fieldset class="m-0 flex min-w-0 flex-col gap-4 rounded-tile border border-border p-4">
                <legend class="px-1 text-small text-fg-2">{{ l.name.trim() || `List ${i + 1}` }}</legend>
                <TextField :id="fieldId(l.key, 'name')" v-model="l.name" label="Name" placeholder="Operations" :error="errorOf(i, 'name')" />
                <TextAreaField
                  :id="fieldId(l.key, 'addresses')" v-model="l.addresses" label="Email addresses" :rows="3" placeholder="it-operations@example.se"
                  hint="One per line. Everyone on the list sees the others." :error="errorOf(i, 'addresses')"
                />
                <fieldset
                  class="m-0 min-w-0 border-0 p-0" tabindex="-1" :data-error="errorOf(i, 'topics') ? '' : undefined"
                  :aria-describedby="errorOf(i, 'topics') ? fieldId(l.key, 'topics-error') : undefined"
                >
                  <legend class="mb-1 p-0 font-medium">Tell them about</legend>
                  <div class="grid gap-1 sm:grid-cols-2">
                    <CheckField
                      v-for="t in NOTIFICATION_TOPICS" :key="t" :model-value="l.topics.includes(t)" :label="NOTIFICATION_TOPIC_LABEL[t].label"
                      :description="NOTIFICATION_TOPIC_LABEL[t].description" @update:model-value="toggle(l, t, $event)"
                    />
                  </div>
                  <div v-if="errorOf(i, 'topics')" :id="fieldId(l.key, 'topics-error')" class="mt-2"><InlineError :message="errorOf(i, 'topics')!" /></div>
                </fieldset>
                <div class="flex justify-end">
                  <UiButton variant="danger" icon="delete" :aria-label="`Remove ${l.name.trim() || `list ${i + 1}`}`" @click="remove(i)">Remove</UiButton>
                </div>
              </fieldset>
            </li>
          </ul>
          <UiButton id="email-list-add" icon="add" :disabled="lists.length >= MAX_LISTS" :data-error="errors.recipients ? '' : undefined" @click="add">Add list</UiButton>
          <p v-if="lists.length >= MAX_LISTS" class="mb-0 mt-2 text-small text-fg-3">At most {{ MAX_LISTS }} lists.</p>
          <InlineError v-if="errors.recipients" class="mt-3" :message="errors.recipients" />
        </section>

        <section aria-labelledby="email-server-h">
          <h3 id="email-server-h" class="m-0 text-body font-semibold text-fg">Mail server</h3>
          <p class="mb-4 mt-1 text-small text-fg-2">Your organisation’s own SMTP server or relay. The admin API connects to it, not your browser.</p>
          <div class="grid gap-4 sm:grid-cols-2">
            <TextField id="email-host" v-model="host" label="Server" placeholder="smtp.example.se" :error="errors.host" />
            <TextField id="email-port" v-model="port" label="Port" inputmode="numeric" short :error="errors.port" />
            <div class="sm:col-span-2"><SelectField id="email-security" label="Encryption" :model-value="security" :options="SECURITY" :error="errors.security" @update:model-value="chooseSecurity" /></div>
            <TextField id="email-user" v-model="userName" label="User name" hint="Leave empty if the server takes mail without signing in." :error="errors.username" />
            <TextField
              id="email-password" v-model="password" label="Password" type="password" :error="errors.password" :disabled="!userName.trim()"
              :hint="settings?.passwordSet ? 'One is stored. Type a new one to replace it.' : 'Stored encrypted and never shown again.'"
            />
            <TextField id="email-from" v-model="fromAddress" label="Sender address" inputmode="email" placeholder="fors@example.se" :error="errors.fromaddress" />
            <TextField id="email-console-url" v-model="consoleUrl" label="Address of this console" inputmode="url" hint="For the link in emails. Empty: no link." :error="errors.consoleurl" />
          </div>
        </section>

        <FormError :message="formError" :changed="changed" :load="loadNew" />
        <SaveBar :changes="changes" :saving="saving" @save="save" @discard="show(settings!)" />
      </form>

      <section class="mt-8" aria-labelledby="email-test-h">
        <h3 id="email-test-h" class="m-0 text-body font-semibold text-fg">Send a test</h3>
        <p class="mb-3 mt-1 text-small text-fg-2">Uses the mail server as it is above, saved or not.</p>
        <form class="flex flex-col items-start gap-3" novalidate @submit.prevent="test">
          <div class="w-full"><TextField id="email-test-to" v-model="testTo" label="Send to" inputmode="email" :error="errors.to" /></div>
          <UiButton type="submit" :loading="testing" :disabled="!testTo.trim()">Send test email</UiButton>
        </form>
        <InlineError v-if="testError" class="mt-3" :message="testError" />
        <InlineError v-else-if="refusal" class="mt-3" :message="refusal" />
        <p role="status" class="mb-0 mt-3 text-fg-2"><template v-if="result?.sent && !refusal">The mail server took the test email. Check that it arrived, also in the junk folder.</template></p>
      </section>
      <p v-if="settings?.lastSentAt || settings?.updatedAt" class="mb-0 mt-4 text-small text-fg-3">
        <template v-if="settings.lastSentAt">Last notification sent {{ formatDateTime(settings.lastSentAt) }}. </template>
        <template v-if="settings.updatedAt">Settings last changed {{ formatDateTime(settings.updatedAt) }}. Changes are in the audit log.</template>
      </p>
    </div>
  </AsyncState>
</template>
