<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { KEY_STATUSES, type CreateKeyResponse, type KeyStatus, type RotateKeyResponse, type VirtualKey } from '@/api/types'
import { IS_ID, ONE_OF, useQueryFilters } from '@/composables/useQueryFilters'
import { useQueryItem } from '@/composables/useQueryItem'
import { useSortedPage } from '@/composables/useTableView'
import { useKeysStore } from '@/stores/keys'
import { useTeamsStore } from '@/stores/teams'
import { useUiStore } from '@/stores/ui'
import { INTEGRATION_ROLE, KEY_STATUS, modelsLabel, matches, plural } from '@/utils/labels'
import { formatDate, formatDateTime, formatNumber, formatRelative } from '@/utils/format'
import { EXPIRING_SOON_DAYS, UNUSED_DAYS, endsAt, expiresSoon, isUnused } from '@/utils/keyExpiry'
import KeyDetailDrawer from '@/components/keys/KeyDetailDrawer.vue'
import KeyFormDrawer from '@/components/keys/KeyFormDrawer.vue'
import RotateKeyDialog from '@/components/keys/RotateKeyDialog.vue'
import AsyncState from '@/components/ui/AsyncState.vue'
import ConfirmDialog from '@/components/ui/ConfirmDialog.vue'
import DataTable, { type Column } from '@/components/ui/DataTable.vue'
import KeyStatusBadge from '@/components/shared/KeyStatusBadge.vue'
import Pagination from '@/components/ui/Pagination.vue'
import PageHeader from '@/components/ui/PageHeader.vue'
import ResidencyLabel from '@/components/shared/ResidencyLabel.vue'
import SecretDialog from '@/components/ui/SecretDialog.vue'
import FilterBar from '@/components/ui/FilterBar.vue'
import type { BarFilter } from '@/components/ui/filterBox'
import UiBadge from '@/components/ui/UiBadge.vue'
import UiButton from '@/components/ui/UiButton.vue'

const keys = useKeysStore()
const teams = useTeamsStore()
const ui = useUiStore()

// Layout rule 2: the search and the chips, kept in the address (?q=chat&status=Revoked, ?expiry=soon, ?used=unused, and
// ?team=<id> from Organisation); the
// counts are in the chips' options (Q2 of the layout audit).
const query = useQueryFilters(
  { q: '', team: '', status: '', expiry: '', used: '' },
  { team: IS_ID, status: ONE_OF(KEY_STATUSES), expiry: ONE_OF(['soon', 'none']), used: ONE_OF(['unused']) },
)
const { filters, active } = query
const bar = ref<InstanceType<typeof FilterBar> | null>(null)
const selectedId = ref<string | null>(null)
/** The key whose details are open, in the address: `/keys?key=<id>` can be shared. */
const openId = useQueryItem('key')
const detailOpen = computed({
  get: () => openId.value !== null && selected.value?.id === openId.value,
  set: (open) => {
    if (!open) openId.value = null
  },
})
/** Set by *Create key* on a new team: opens the form with the team chosen. */
const newFor = useQueryItem('newFor')
const newTeam = ref<string | null>(null)
const formOpen = ref(false)
const editing = ref<VirtualKey | null>(null)
const copying = ref<VirtualKey | null>(null)
const rotateOpen = ref(false)
const revokeOpen = ref(false)
const secretOpen = ref(false)
// Kept in memory only and cleared as soon as the dialog closes.
const secret = ref('')

const columns: Column[] = [
  { key: 'key', label: 'Key', sortable: true },
  { key: 'owner', label: 'Owner', sortable: true },
  { key: 'status', label: 'Status', sortable: true },
  { key: 'expires', label: 'Expires', sortable: true },
  { key: 'access', label: 'Access' },
  { key: 'lastUsed', label: 'Last used', sortable: true },
]

const selected = computed(() => keys.items.find((k) => k.id === selectedId.value) ?? null)

const statusOptions = computed(() => {
  const count = (s: KeyStatus) => keys.items.filter((k) => k.status === s).length
  const options: { value: string; label: string }[] = []
  for (const s of KEY_STATUSES) {
    const n = count(s)
    // Disabled is rare, so it only appears when a key has that status.
    if (s !== 'Disabled' || n > 0 || filters.status === s) options.push({ value: s, label: `${KEY_STATUS[s].label} (${n})` })
  }
  return options
})

const withoutExpiry = (k: VirtualKey) => k.status === 'Active' && !k.expiresAt
const expiryOptions = computed(() => [
  { value: 'soon', label: `Within ${EXPIRING_SOON_DAYS} days (${keys.items.filter((k) => expiresSoon(k)).length})` },
  { value: 'none', label: `No expiry (${keys.items.filter(withoutExpiry).length})` },
])
const usedOptions = computed(() => [{ value: 'unused', label: `Not for ${UNUSED_DAYS} days (${keys.items.filter((k) => isUnused(k)).length})` }])

/** The teams that have keys, and the chosen one: Organisation links here for a team without keys too. */
const teamOptions = computed(() => {
  const options = new Map(keys.items.map((k) => [k.teamId, { value: k.teamId, label: k.teamName ?? k.teamId, hint: k.departmentName ?? undefined }]))
  if (filters.team && !options.has(filters.team)) {
    const team = teams.items.find((t) => t.id === filters.team)
    options.set(filters.team, { value: filters.team, label: team?.name ?? 'Team without keys', hint: team?.departmentName ?? undefined })
  }
  return [...options.values()].sort((a, b) => a.label.localeCompare(b.label, 'sv'))
})

const filtered = computed(() => {
  const query = filters.q.trim().toLowerCase()
  return keys.items.filter((k) => {
    if (filters.team && k.teamId !== filters.team) return false
    if (filters.status && k.status !== filters.status) return false
    if (filters.expiry === 'soon' && !expiresSoon(k)) return false
    if (filters.expiry === 'none' && !withoutExpiry(k)) return false
    if (filters.used === 'unused' && !isUnused(k)) return false
    if (!query) return true
    return [k.name, k.prefix, k.teamName, k.departmentName, k.integrationName].some((v) => v?.toLowerCase().includes(query))
  })
})

const time = (value: string | null) => (value ? Date.parse(value) : null)
const { sorted, paged, page, pageSize, reveal, sortKey, sortDir, toggleSort } = useSortedPage(
  filtered,
  {
    key: (k) => k.name,
    owner: (k) => `${k.teamName} ${k.departmentName}`,
    status: (k) => KEY_STATUSES.indexOf(k.status),
    expires: (k) => time(endsAt(k)),
    lastUsed: (k) => time(k.lastUsedAt),
  },
  { key: 'key' },
  { restartOn: () => ({ ...filters }) },
)

const summary = computed(() => {
  const active = keys.items.filter((k) => k.status === 'Active').length
  return `${plural(keys.items.length, 'key')}, ${active} active.`
})

const chips = computed<BarFilter[]>(() => [
  { key: 'status', label: 'Status', plural: 'Statuses', any: `All (${keys.items.length})`, options: statusOptions.value },
  { key: 'team', label: 'Team', plural: 'Teams', any: 'All teams', options: teamOptions.value },
  { key: 'expiry', label: 'Expires', any: 'Any time', options: expiryOptions.value },
  { key: 'used', label: 'Used', any: 'Any time', options: usedOptions.value },
])
const filtering = computed(() => active.value.length > 0)

function clearFilters(): void {
  bar.value?.clear()
}

function openDetail(key: VirtualKey): void {
  selectedId.value = key.id
  openId.value = key.id
}

/** Opens the key that the address names, on its page of the list. */
async function openFromAddress(id: string | null): Promise<void> {
  if (!id || selectedId.value === id) return
  selectedId.value = id
  if (!selected.value) await keys.load() // not read yet, or made since
  if (openId.value !== id || keys.error) return
  if (selected.value) reveal((k) => k.id === id)
  else {
    openId.value = null
    ui.notify('The key in the link does not exist, or you may not see it.')
  }
}

function openCreate(): void {
  newTeam.value = null
  editing.value = null
  copying.value = null
  formOpen.value = true
}

function openDuplicate(): void {
  editing.value = null
  copying.value = selected.value
  detailOpen.value = false
  formOpen.value = true
}

function openEdit(): void {
  editing.value = selected.value
  copying.value = null
  detailOpen.value = false
  formOpen.value = true
}

function showSecret(value: string): void {
  secret.value = value
  secretOpen.value = true
}

function onCreated(result: CreateKeyResponse): void {
  selectedId.value = result.key.id
  reveal((k) => k.id === result.key.id)
  if (result.secret === null) {
    // A key assigned to an integration has no secret; the integration finds it by its id.
    ui.notify(`${result.key.name} assigned to ${result.key.integrationName ?? 'the integration'}`)
    openDetail(result.key)
    return
  }
  showSecret(result.secret)
}

function onSaved(key: VirtualKey): void {
  ui.notify(`${key.name} saved`)
  openDetail(key)
}

function onRotated(result: RotateKeyResponse): void {
  if (detailOpen.value) openId.value = result.key.id
  selectedId.value = result.key.id
  reveal((k) => k.id === result.key.id)
  showSecret(result.secret)
}

function onSecretDone(): void {
  ui.notify('Key ready to use')
}

watch(secretOpen, (open) => {
  if (!open) secret.value = ''
})

async function revoke(): Promise<void> {
  if (!selected.value) return
  const key = await keys.revoke(selected.value.id)
  ui.notify(`${key.name} revoked`)
}

function createFromAddress(): void {
  if (!newFor.value) return
  const team = newFor.value
  newFor.value = null
  openCreate()
  newTeam.value = team
}

watch(openId, openFromAddress)
watch(newFor, createFromAddress)
onMounted(() => {
  createFromAddress()
  if (openId.value) void openFromAddress(openId.value)
  else void keys.load()
})
onBeforeUnmount(() => {
  secret.value = ''
})
</script>

<template>
  <PageHeader title="Keys" :description="summary">
    <UiButton variant="primary" icon="add" @click="openCreate">New key</UiButton>
  </PageHeader>

  <FilterBar
    ref="bar" class="mb-4" label="Filter keys" :query="query" :filters="chips" :count="matches(sorted.length, keys.items.length, 'key')"
    :search="{ id: 'key-search', label: 'Search keys', placeholder: 'Search by name, prefix, team or integration' }"
  />

  <AsyncState :loading="keys.loading" :error="keys.error" :empty="keys.items.length === 0" empty-text="No keys yet. Create one to give an application access." @retry="keys.load()">
    <DataTable
      :columns="columns"
      :rows="paged"
      :sort-key="sortKey"
      :sort-dir="sortDir"
      :row-key="(k) => k.id"
      caption="Virtual keys"
      clickable
      clearable
      :selected-key="detailOpen ? selectedId : null"
      empty-text="No keys match your filters."
      @row-click="openDetail"
      @clear="clearFilters"
      @sort="toggleSort"
    >
      <template #cell-key="{ row }">
        <span class="block font-medium">{{ row.name }}</span>
        <span class="block font-mono text-caption text-fg-3">{{ row.prefix }}</span>
        <span v-if="row.integrationName" class="block text-caption text-fg-3">{{ INTEGRATION_ROLE[row.integrationRole ?? 'None'].label }} · {{ row.integrationName }}</span>
      </template>
      <template #cell-owner="{ row }">
        <span class="block" lang="sv">{{ row.teamName }}</span>
        <span class="block text-caption text-fg-3" lang="sv">{{ row.departmentName }}</span>
      </template>
      <template #cell-status="{ row }"><KeyStatusBadge :status="row.status" /></template>
      <template #cell-expires="{ row }">
        <UiBadge v-if="expiresSoon(row)" tone="warn" :label="formatDate(row.expiresAt)" />
        <span v-else-if="row.status === 'InGracePeriod'" class="text-fg-2">Stops {{ formatDateTime(endsAt(row)) }}</span>
        <span v-else-if="endsAt(row)" :class="row.status === 'Expired' ? 'text-fg-3' : 'text-fg-2'">{{ formatDate(endsAt(row)) }}</span>
        <span v-else class="text-fg-3">{{ row.status === 'Revoked' ? '—' : 'Never' }}</span>
      </template>
      <template #cell-access="{ row }">
        <span class="block max-w-64 truncate font-mono text-small" :class="{ 'font-sans': row.allowedModels.length === 0 }">{{ modelsLabel(row.allowedModels) }}</span>
        <span class="block text-caption">
          <span v-if="row.allowedResidencies.length === 0" class="text-fg-3">Any residency</span>
          <span v-else class="flex flex-wrap gap-x-2"><ResidencyLabel v-for="r in row.allowedResidencies" :key="r" :residency="r" /></span>
        </span>
      </template>
      <template #cell-lastUsed="{ row }"><span :class="row.lastUsedAt ? 'text-fg-2' : 'text-fg-3'">{{ row.lastUsedAt ? formatRelative(row.lastUsedAt) : 'Never used' }}</span></template>
    </DataTable>
    <Pagination v-if="sorted.length > pageSize" v-model:page="page" :page-size="pageSize" :total="sorted.length" label="Key pages" />
    <p v-else-if="filtering && filtered.length > 0" class="mt-3 text-small text-fg-3">Showing {{ formatNumber(filtered.length) }} of {{ formatNumber(keys.items.length) }}.</p>
  </AsyncState>

  <KeyDetailDrawer v-model:open="detailOpen" :key-data="selected" @rotate="rotateOpen = true" @edit="openEdit" @duplicate="openDuplicate" @revoke="revokeOpen = true" />
  <KeyFormDrawer v-model:open="formOpen" :existing="editing" :copy-of="copying" :team-id="newTeam" @created="onCreated" @saved="onSaved" />
  <RotateKeyDialog v-model:open="rotateOpen" :key-data="selected" @rotated="onRotated" />
  <ConfirmDialog
    v-model:open="revokeOpen"
    :title="`Revoke ${selected?.name ?? 'key'}?`"
    consequence="Requests fail with key_revoked straight away. This can’t be undone."
    confirm-label="Revoke key"
    danger
    :action="revoke"
  />
  <SecretDialog v-model:open="secretOpen" :secret="secret" @done="onSecretDone" />
</template>
