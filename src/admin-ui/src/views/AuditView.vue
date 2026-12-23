<script setup lang="ts">
import { onMounted, ref, watch } from 'vue'
import { useDebouncedWatch } from '@/composables/useDebouncedWatch'
import { ONE_OF, useQueryFilters } from '@/composables/useQueryFilters'
import { AUDIT_ENTITIES, type AuditEntry } from '@/api/types'
import { useOpsStore } from '@/stores/ops'
import { formatDateTime } from '@/utils/format'
import { AUDIT_ENTITY_LABEL } from '@/utils/labels'
import AsyncState from '@/components/ui/AsyncState.vue'
import DataTable, { type Column } from '@/components/ui/DataTable.vue'
import PageHeader from '@/components/ui/PageHeader.vue'
import Pagination from '@/components/ui/Pagination.vue'
import FilterBar from '@/components/ui/FilterBar.vue'
import type { BarFilter } from '@/components/ui/filterBox'

const PAGE_SIZE = 50
const entityOptions = AUDIT_ENTITIES.map((t) => ({ value: t, label: AUDIT_ENTITY_LABEL[t] }))

const columns: Column[] = [
  { key: 'timestamp', label: 'Time' },
  { key: 'actor', label: 'Actor' },
  { key: 'action', label: 'Action' },
  { key: 'entity', label: 'What' },
  { key: 'details', label: 'Details' },
]

const ops = useOpsStore()
const page = ref(1)
// Layout rule 2: Type and Who are chips kept in the address (?type=Team&actor=anna), as Källa's audit log has them.
const query = useQueryFilters({ type: '', actor: '' }, { type: ONE_OF(AUDIT_ENTITIES) })
const { filters, active } = query
const bar = ref<InstanceType<typeof FilterBar> | null>(null)
const chips: BarFilter[] = [
  { key: 'type', label: 'Type', plural: 'Types', any: 'All types', options: entityOptions },
  { key: 'actor', label: 'Who', any: 'Anyone', hint: 'A name, e-mail or sign-in subject' },
]

const load = () =>
  ops.loadAudit({ page: page.value, pageSize: PAGE_SIZE, entityType: filters.type || undefined, actor: filters.actor.trim() || undefined })

function reload(): void {
  page.value = 1
  void load()
}
// A type applies at once; who is typed, so it waits until the typing stops.
watch(() => filters.type, reload)
useDebouncedWatch(() => filters.actor, reload, 300)

function setPage(next: number): void {
  page.value = next
  void load()
}

const typeLabel = (entry: AuditEntry) => (AUDIT_ENTITY_LABEL as Record<string, string>)[entry.entityType] ?? entry.entityType
/** What was changed, by name. An id says nothing here, so it is in the details; a word such as a file's name or a scope is shown. */
const subject = (entry: AuditEntry) => entry.entityName ?? (entry.entityId && !/^(\d+|[0-9a-f-]{36})$/i.test(entry.entityId) ? entry.entityId : null)

/** Where and in which session the entry was made, for the details panel. */
function context(entry: AuditEntry): { label: string; value: string }[] {
  const rows: [string, string | null | undefined][] = [
    ['Id', entry.entityId],
    ['Actor', entry.actorName ? entry.actor : null],
    ['Roles', [entry.actorRoles, entry.actorDepartments].filter(Boolean).join(' · ')],
    ['Address', entry.sourceAddress],
    ['Session', entry.sessionId],
    ['Request', entry.requestId],
    ['Browser', entry.userAgent],
  ]
  return rows.filter((r): r is [string, string] => !!r[1]).map(([label, value]) => ({ label, value }))
}

onMounted(load)
</script>

<template>
  <PageHeader title="Audit log" description="Who changed what, and when. Metadata only." />

  <FilterBar ref="bar" class="mb-4" label="Filter the audit log" :query="query" :filters="chips" />

  <AsyncState :loading="ops.auditLoading" :error="ops.auditError" @retry="load">
    <DataTable
      :columns="columns"
      :rows="ops.audit.items"
      :row-key="(e) => String(e.id)"
      caption="Audit log entries"
      :clearable="active.length > 0"
      empty-text="No audit entries match."
      @clear="bar?.clear()"
    >
      <template #cell-timestamp="{ row }"><span class="tabular">{{ formatDateTime(row.timestamp, true) }}</span></template>
      <template #cell-actor="{ row }">
        {{ row.actorName ?? row.actor }}
      </template>
      <template #cell-action="{ row }">{{ row.action }}</template>
      <template #cell-entity="{ row }">
        <span class="block">{{ subject(row) ?? typeLabel(row) }}</span>
        <span v-if="subject(row)" class="block text-caption text-fg-3">{{ typeLabel(row) }}</span>
      </template>
      <template #cell-details="{ row }">
        <details v-if="row.details || context(row).length">
          <summary class="cursor-pointer py-1 text-accent-ink max-md:py-3">Show<span class="sr-only"> details for entry {{ row.id }}</span></summary>
          <dl v-if="context(row).length" class="mt-2 grid grid-cols-[auto_1fr] gap-x-3 gap-y-0.5 text-small">
            <template v-for="item in context(row)" :key="item.label">
              <dt class="text-fg-3">{{ item.label }}</dt>
              <dd class="m-0 break-all font-mono">{{ item.value }}</dd>
            </template>
          </dl>
          <pre v-if="row.details" class="mt-2 whitespace-pre-wrap [overflow-wrap:anywhere] font-mono text-small">{{ row.details }}</pre>
        </details>
        <span v-else class="text-fg-3">—</span>
      </template>
    </DataTable>
    <Pagination :page="page" :page-size="PAGE_SIZE" :total="ops.audit.total" label="Audit log pages" @update:page="setPage" />
  </AsyncState>
</template>
