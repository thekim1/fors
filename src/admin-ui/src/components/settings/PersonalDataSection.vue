<script setup lang="ts">
import { computed, nextTick, onMounted, ref, watch } from 'vue'
import { api } from '@/api'
import { isApiError } from '@/api/client'
import type { ChangedProblem, PiiFilter, PiiFilterMode, PiiSettings, PiiTestResult } from '@/api/types'
import { useDirty } from '@/composables/useDirty'
import { useUiStore } from '@/stores/ui'
import { formatDateTime } from '@/utils/format'
import { PII_FILTER_MODE_LABEL, piiCategoryLabel } from '@/utils/labels'
import { changedMessage, changedProblem, problemMessage } from '@/utils/problem'
import AsyncState from '@/components/ui/AsyncState.vue'
import FormError from '@/components/shared/FormError.vue'
import InlineError from '@/components/ui/InlineError.vue'
import SaveBar from '@/components/ui/SaveBar.vue'
import SelectField from '@/components/ui/SelectField.vue'
import TextAreaField from '@/components/ui/TextAreaField.vue'
import TextField from '@/components/ui/TextField.vue'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'

const MAX_FILTERS = 50
const MAX_TEXT = 20_000
const MODES = (Object.keys(PII_FILTER_MODE_LABEL) as PiiFilterMode[]).map((m) => ({ value: m, label: PII_FILTER_MODE_LABEL[m] }))

const emit = defineEmits<{ (e: 'dirty', value: boolean): void }>()
const ui = useUiStore()

/** A filter being edited; `key` keeps its fields apart while others are removed. */
type Draft = PiiFilter & { key: number }
let nextKey = 0

const settings = ref<PiiSettings | null>(null)
const loading = ref(true)
const loadError = ref<unknown>(null)
const saving = ref(false)
const filters = ref<Draft[]>([])
const exceptions = ref('')
/** By field as the API names it, in lower case: `filters[0].pattern`, `exceptions`. */
const errors = ref<Record<string, string>>({})
const formError = ref<string | null>(null)
const changed = ref<ChangedProblem | null>(null)
const testText = ref('')
const testing = ref(false)
const testError = ref<string | null>(null)
const result = ref<PiiTestResult | null>(null)

const draft = computed(() => ({
  filters: filters.value.map(({ name, pattern, placeholder, mode }): PiiFilter => ({ name: name.trim(), pattern, placeholder: placeholder.trim(), mode })),
  exceptions: exceptions.value.split('\n').map((e) => e.trim()).filter(Boolean),
}))
const { changes, dirty, reset } = useDirty(() => draft.value)
watch(dirty, (value) => emit('dirty', value))
// What a test said is about the filters it was run with.
watch([draft, testText], () => (result.value = null), { deep: true })

function show(value: PiiSettings): void {
  settings.value = value
  filters.value = value.filters.map((f) => ({ ...f, key: nextKey++ }))
  exceptions.value = value.exceptions.join('\n')
  errors.value = {}
  formError.value = null
  changed.value = null
  reset()
}

const loadNew = async (): Promise<void> => show(await api.settings.personalData())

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

const fieldId = (key: number, field: string) => `pii-filter-${key}-${field}`
const errorOf = (index: number, field: string) => errors.value[`filters[${index}].${field}`] ?? null

async function add(): Promise<void> {
  const key = nextKey++
  filters.value.push({ key, name: '', pattern: '', placeholder: '', mode: 'RecordOnly' })
  await nextTick()
  document.getElementById(fieldId(key, 'name'))?.focus()
}

async function remove(index: number): Promise<void> {
  filters.value.splice(index, 1)
  errors.value = {} // they name filters by position
  await nextTick()
  document.getElementById('pii-filter-add')?.focus()
}

/** Shows what the server refused at its field and moves there; returns the message when it belongs to none. */
async function refuse(error: unknown): Promise<string | null> {
  const fields = isApiError(error) ? Object.entries(error.fieldErrors) : []
  errors.value = Object.fromEntries(fields.map(([field, messages]) => [field.toLowerCase(), messages[0] ?? 'Check this field.']))
  await nextTick()
  const first = document.querySelector<HTMLElement>('[data-test=personal-data-form] [aria-invalid=true]')
  first?.focus()
  return first ? null : problemMessage(error)
}

async function save(): Promise<void> {
  saving.value = true
  formError.value = null
  try {
    show(await api.settings.updatePersonalData({ ...draft.value, version: settings.value?.version }))
    ui.notify('Personal data filters saved')
  } catch (e) {
    changed.value = changedProblem(e)
    formError.value = changed.value ? changedMessage(changed.value) : await refuse(e)
  } finally {
    saving.value = false
  }
}

async function test(): Promise<void> {
  testing.value = true
  testError.value = null
  errors.value = {}
  try {
    result.value = await api.settings.testPersonalData({ text: testText.value, ...draft.value })
  } catch (e) {
    testError.value = (await refuse(e)) ?? 'Correct the marked fields first.'
  } finally {
    testing.value = false
  }
}

onMounted(load)
</script>

<template>
  <AsyncState :loading="loading" :error="loadError" :empty="!settings" @retry="load">
    <div v-if="settings" class="flex flex-col gap-3 text-fg-2">
      <p class="m-0">
        These apply to every key with a PII policy other than Off, and to every request when a routing rule asks about personal data. The key’s policy decides what happens to a match: record it, redact it,
        block the request or keep it on-prem.
      </p>
      <p class="m-0">
        Always looked for:
        <template v-for="(c, i) in settings.builtIn" :key="c">{{ i ? ', ' : '' }}{{ piiCategoryLabel(c) }}</template>.
        Personal identity numbers cannot be turned off or excepted.
      </p>
    </div>

    <form class="mt-6 flex flex-col gap-8" novalidate data-test="personal-data-form" @submit.prevent="save">
      <section aria-labelledby="pii-filters-h">
        <h3 id="pii-filters-h" class="m-0 text-body font-semibold text-fg">Your own filters</h3>
        <p class="mb-4 mt-1 text-small text-fg-2">
          Something your organisation treats as personal data, such as a case number. The pattern is a regular expression and ignores case.
          Start with “{{ PII_FILTER_MODE_LABEL.RecordOnly }}”: matches show in PII incidents and nothing else happens.
        </p>
        <ul v-if="filters.length" class="mb-4 flex list-none flex-col gap-4 p-0">
          <li v-for="(f, i) in filters" :key="f.key" data-test="pii-filter">
            <fieldset class="m-0 grid gap-3 rounded-tile border border-border p-4 sm:grid-cols-2">
              <legend class="px-1 text-small text-fg-2">{{ f.name.trim() || `Filter ${i + 1}` }}</legend>
              <TextField :id="fieldId(f.key, 'name')" v-model="f.name" label="Name" placeholder="Diarienummer" hint="Clients see it when a request is blocked." :error="errorOf(i, 'name')" />
              <TextField :id="fieldId(f.key, 'placeholder')" v-model="f.placeholder" label="Replaced with" placeholder="DIARIENUMMER" hint="Shown in brackets when a key redacts." :error="errorOf(i, 'placeholder')" />
              <div class="sm:col-span-2">
                <TextField :id="fieldId(f.key, 'pattern')" v-model="f.pattern" label="Pattern" placeholder="\bKS-\d{4}/\d{5}\b" mono :error="errorOf(i, 'pattern')" />
              </div>
              <SelectField :id="fieldId(f.key, 'mode')" label="When it matches" :model-value="f.mode" :options="MODES" @update:model-value="f.mode = $event as PiiFilterMode" />
              <div class="flex items-end justify-end">
                <UiButton variant="danger" icon="delete" :aria-label="`Remove ${f.name.trim() || `filter ${i + 1}`}`" @click="remove(i)">Remove</UiButton>
              </div>
            </fieldset>
          </li>
        </ul>
        <UiButton id="pii-filter-add" icon="add" :disabled="filters.length >= MAX_FILTERS" @click="add">Add filter</UiButton>
        <p v-if="filters.length >= MAX_FILTERS" class="mb-0 mt-2 text-small text-fg-3">At most {{ MAX_FILTERS }} filters.</p>
      </section>

      <TextAreaField
        id="pii-exceptions"
        v-model="exceptions"
        label="Never flag"
        :rows="4"
        placeholder="info@example.se"
        :error="errors.exceptions"
        hint="One per line: an email address, *@example.se for a whole domain, or a phone number such as your switchboard’s."
      />

      <FormError :message="formError" :changed="changed" :load="loadNew" />
      <SaveBar :changes="changes" :saving="saving" consequence="Takes effect on the gateways within seconds" @save="save" @discard="show(settings!)" />
    </form>

    <section class="mt-8" aria-labelledby="pii-test-h">
      <h3 id="pii-test-h" class="m-0 text-body font-semibold text-fg">Try it</h3>
      <p class="mb-3 mt-1 text-small text-fg-2">Uses the filters as they are above, saved or not. The text is not stored or logged; use made-up data all the same.</p>
      <form class="flex flex-col items-start gap-3" novalidate @submit.prevent="test">
        <div class="w-full"><TextAreaField id="pii-test-text" v-model="testText" label="Text" :rows="4" :error="testText.length > MAX_TEXT ? 'At most 20,000 characters.' : null" /></div>
        <UiButton type="submit" :loading="testing" :disabled="!testText.trim() || testText.length > MAX_TEXT">Test</UiButton>
      </form>
      <InlineError v-if="testError" class="mt-3" :message="testError" />
      <div role="status" class="mt-4">
        <div v-if="result" data-test="pii-test-result" class="flex flex-col gap-3">
          <p v-if="!result.matches.length" class="m-0">Nothing found.</p>
          <template v-else>
            <ul class="m-0 flex list-none flex-wrap gap-2 p-0">
              <li v-for="(m, i) in result.matches" :key="i">
                <UiBadge :dot="false">{{ piiCategoryLabel(m.category) }}: <span class="font-mono">{{ m.value }}</span><template v-if="m.recordOnly"> (recorded only)</template></UiBadge>
              </li>
            </ul>
            <div>
              <p class="mb-1 mt-0 text-small text-fg-2">Sent on by a key that redacts:</p>
              <p class="m-0 whitespace-pre-wrap break-words rounded-tile bg-surface-2 p-3" data-test="pii-test-redacted">{{ result.redacted }}</p>
            </div>
          </template>
        </div>
      </div>
    </section>
    <p v-if="settings?.updatedAt" class="mb-0 mt-4 text-small text-fg-3">The gateway’s settings last changed {{ formatDateTime(settings.updatedAt) }}. Changes are in the audit log.</p>
  </AsyncState>
</template>
