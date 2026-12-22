<script setup lang="ts">
import { nextTick, ref } from 'vue'
import { ENDPOINT_OPTIONS } from '@/utils/labels'
import SelectField from '../ui/SelectField.vue'
import TextField from '../ui/TextField.vue'
import UiButton from '../ui/UiButton.vue'
import { CONDITION_FIELDS, CONDITION_OPS, kindOf, newRow, rowProblem, type ConditionRow } from './conditionRows'

/** The rows of a condition. `showProblems` marks the unfinished ones; before that they only say what is missing below. */
const props = defineProps<{ modelValue: ConditionRow[]; idPrefix: string; showProblems?: boolean }>()
const emit = defineEmits<{ (e: 'update:modelValue', value: ConditionRow[]): void }>()

const list = ref<HTMLElement | null>(null)

function change(index: number, patch: Partial<ConditionRow>): void {
  emit('update:modelValue', props.modelValue.map((r, i) => (i === index ? { ...r, ...patch } : r)))
}

/** Another field: the comparison and value stay when they still make sense. */
function setField(index: number, field: string): void {
  const row = props.modelValue[index]!
  const same = kindOf(field) === kindOf(row.field) && field !== 'endpoint' && row.field !== 'endpoint'
  change(index, same ? { field } : { ...newRow(field), uid: row.uid })
}

async function add(): Promise<void> {
  emit('update:modelValue', [...props.modelValue, newRow()])
  await nextTick()
  list.value?.querySelector<HTMLElement>('li:last-child select')?.focus()
}

async function remove(index: number): Promise<void> {
  emit('update:modelValue', props.modelValue.filter((_, i) => i !== index))
  await nextTick()
  // The row's button is gone: to the row that took its place, else the last one, else Add.
  const rows = list.value?.querySelectorAll('li') ?? []
  const row = rows[index] ?? rows[rows.length - 1]
  ;(row?.querySelector<HTMLElement>('select') ?? list.value?.querySelector<HTMLElement>('[data-test=add-row]'))?.focus()
}

const endpoints = (value: string) => [
  { value: '', label: 'Choose an endpoint' },
  ...ENDPOINT_OPTIONS,
  ...(value && !ENDPOINT_OPTIONS.some((o) => o.value === value) ? [{ value, label: value }] : []),
]
</script>

<template>
  <div ref="list" class="flex flex-col gap-3">
    <ul v-if="modelValue.length" class="m-0 flex list-none flex-col gap-3 p-0">
      <li v-for="(row, i) in modelValue" :key="row.uid">
        <div role="group" :aria-label="`Condition ${i + 1}`" class="flex flex-col gap-3 rounded-tile bg-surface-2 p-4">
          <div class="flex items-center justify-between gap-3">
            <span class="text-small font-medium text-fg-2">{{ i === 0 ? 'When' : 'and' }}</span>
            <UiButton size="sm" variant="danger" icon="delete" :aria-label="`Remove condition ${i + 1}`" @click="remove(i)">Remove</UiButton>
          </div>
          <div class="grid grid-cols-2 gap-3 max-md:grid-cols-1">
            <SelectField :id="`${idPrefix}-field-${i}`" :model-value="row.field" label="Field" :options="CONDITION_FIELDS" @update:model-value="setField(i, $event)" />
            <TextField
              v-if="row.field === 'headers'" :id="`${idPrefix}-name-${i}`" :model-value="row.name" label="Header name" mono placeholder="x-fors-tier"
              :error="showProblems && !row.name.trim() ? rowProblem(row) : null" @update:model-value="change(i, { name: $event })"
            />
            <SelectField :id="`${idPrefix}-op-${i}`" :model-value="row.op" label="Comparison" :options="CONDITION_OPS[kindOf(row.field)]" @update:model-value="change(i, { op: $event })" />
            <SelectField
              v-if="row.field === 'endpoint' && (row.op === '==' || row.op === '!=')" :id="`${idPrefix}-value-${i}`" :model-value="row.value" label="Value"
              :options="endpoints(row.value)" :error="showProblems ? rowProblem(row) : null" @update:model-value="change(i, { value: $event })"
            />
            <TextField
              v-else-if="kindOf(row.field) !== 'flag'" :id="`${idPrefix}-value-${i}`" :model-value="row.value" label="Value" :mono="kindOf(row.field) === 'text'"
              :inputmode="kindOf(row.field) === 'number' ? 'decimal' : undefined"
              :error="showProblems && !(row.field === 'headers' && !row.name.trim()) ? rowProblem(row) : null" @update:model-value="change(i, { value: $event })"
            />
          </div>
        </div>
      </li>
    </ul>
    <div><UiButton icon="add" data-test="add-row" @click="add">Add condition</UiButton></div>
  </div>
</template>
