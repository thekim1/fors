import { computed, markRaw, reactive, ref, watch, type Ref } from 'vue'
import { GATEWAY_ENDPOINTS, REQUEST_OUTCOMES, USAGE_GROUP_BY, type RequestOutcome, type UsageGroupBy, type UsageSummaryRow } from '@/api/types'
import type { BarFilter } from '@/components/ui/filterBox'
import { useModelOptions } from '@/composables/useModelOptions'
import { IS_DAY, ONE_OF, useQueryFilters } from '@/composables/useQueryFilters'
import { KEY_ROLES } from '@/router/nav'
import { useAuthStore } from '@/stores/auth'
import { useDepartmentsStore } from '@/stores/departments'
import { useKeysStore } from '@/stores/keys'
import { useProvidersStore } from '@/stores/providers'
import { useTeamsStore } from '@/stores/teams'
import { ENDPOINT_LABEL, OUTCOME_LABEL } from '@/utils/labels'
import { PERIODS, periodInstants } from '@/utils/period'

export type UsageTab = 'dashboard' | 'requests'
export type UsageQuery = ReturnType<typeof useUsageQuery>

const OUTCOMES = ['errors', ...REQUEST_OUTCOMES] as const
export const OUTCOME_OPTIONS = [{ value: 'errors', label: 'All errors' }, ...REQUEST_OUTCOMES.map((o) => ({ value: o, label: OUTCOME_LABEL[o].label }))]
const ENDPOINT_OPTIONS = GATEWAY_ENDPOINTS.map((e) => ({ value: e, label: ENDPOINT_LABEL[e] }))

/** Summary rows by day before the oldest kept record are monthly totals (yyyy-mm): there are no requests to list, nor a day to filter by. */
export const isMonthOfTotals = (row: UsageSummaryRow, group: UsageGroupBy) => group === 'day' && row.key.length === 7

/** What the Usage page shows: its filters, which both tabs share, and what they ask the API for. */
export function useUsageQuery(tab: Readonly<Ref<UsageTab>>) {
  const departments = useDepartmentsStore()
  const teams = useTeamsStore()
  const keys = useKeysStore()
  const auth = useAuthStore()
  const providers = useProvidersStore()
  const { options: modelOptions } = useModelOptions()
  // Layout rule 2: one filter bar for both tabs, above them, because a filter stands above everything it changes. It is kept in
  // the address under the names other pages link with (requestsLink): `?tab=requests&outcome=errors&period=custom&from=2026-11-24`.
  // The last 7 days by default. *Endpoint* is the dashboard's only (the request list has no such filter). *Outcome* is in the
  // bar on the dashboard, and at the request list on the other tab: a summary of only the failed requests would hide the
  // total. The summary's grouping is a view choice, kept in the address too but not a filter.
  const query = useQueryFilters(
    { period: '7d', from: '', to: '', departmentId: '', teamId: '', keyId: '', model: '', provider: '', outcome: '', endpoint: '' },
    { period: ONE_OF(PERIODS), from: IS_DAY, to: IS_DAY, outcome: ONE_OF(OUTCOMES), endpoint: ONE_OF(GATEWAY_ENDPOINTS) },
  )
  const { filters } = query
  const { filters: view } = useQueryFilters({ group: 'department' }, { group: ONE_OF(USAGE_GROUP_BY) })
  const group = computed(() => view.group as UsageGroupBy)

  /** When the figures were asked for: the pages of the request list and the export cover the same time as the summary. */
  const askedAt = ref(new Date())
  const ask = () => (askedAt.value = new Date())
  const dates = computed(() => periodInstants(filters.period, filters.from, filters.to, askedAt.value))

  const departmentOptions = computed(() => departments.items.map((d) => ({ value: d.id, label: d.name })))
  const teamOptions = computed(() =>
    teams.items.filter((t) => !filters.departmentId || t.departmentId === filters.departmentId).map((t) => ({ value: t.id, label: t.name, hint: t.departmentName ?? undefined })),
  )
  // A viewer may not list keys, so the filter is not offered; a key chosen in the summary (or by a link) still shows as set.
  const canListKeys = computed(() => auth.hasAnyRole(KEY_ROLES))
  const chosenKey = ref({ id: '', name: '' })
  const keyOptions = computed(() => {
    const options: { value: string; label: string; hint?: string }[] = keys.items
      .filter((k) => (!filters.departmentId || k.departmentId === filters.departmentId) && (!filters.teamId || k.teamId === filters.teamId))
      .map((k) => ({ value: k.id, label: k.name, hint: [k.teamName, k.departmentName].filter(Boolean).join(' · ') }))
    if (!canListKeys.value && filters.keyId) options.push({ value: filters.keyId, label: chosenKey.value.id === filters.keyId ? chosenKey.value.name : 'One key' })
    return options
  })
  const modelChipOptions = computed(() => {
    const names = new Set(modelOptions.value.map((m) => m.name))
    if (filters.model) names.add(filters.model)
    return [...names].sort((a, b) => a.localeCompare(b)).map((n) => ({ value: n, label: n }))
  })
  // The summary groups requests no provider handled (refused by the gateway first) under "-".
  const providerChipOptions = computed(() => {
    const names = new Set(providers.items.map((p) => p.name))
    if (filters.provider && filters.provider !== '-') names.add(filters.provider)
    return [...[...names].sort((a, b) => a.localeCompare(b)).map((n) => ({ value: n, label: n })), { value: '-', label: 'No provider (refused)' }]
  })
  const chips = computed<BarFilter[]>(() => [
    { key: 'departmentId', label: 'Department', plural: 'Departments', any: 'All departments', options: departmentOptions.value },
    { key: 'teamId', label: 'Team', plural: 'Teams', any: 'All teams', options: teamOptions.value },
    { key: 'model', label: 'Model', plural: 'Models', any: 'All models', options: modelChipOptions.value },
    ...(canListKeys.value || filters.keyId ? [{ key: 'keyId', label: 'Key', plural: 'Keys', any: 'All keys', options: keyOptions.value }] : []),
    ...(auth.isGatewayAdmin || filters.provider ? [{ key: 'provider', label: 'Provider', plural: 'Providers', any: 'All providers', options: providerChipOptions.value }] : []),
    ...(tab.value === 'dashboard'
      ? [
          { key: 'outcome', label: 'Outcome', plural: 'Outcomes', any: 'All requests', options: OUTCOME_OPTIONS },
          { key: 'endpoint', label: 'Endpoint', plural: 'Endpoints', any: 'All endpoints', options: ENDPOINT_OPTIONS },
        ]
      : []),
  ])

  // A team or key outside the chosen department (or team) no longer applies.
  watch(() => filters.departmentId, () => {
    if (filters.teamId && !teams.items.some((t) => t.id === filters.teamId && t.departmentId === filters.departmentId)) filters.teamId = ''
  })
  watch(() => [filters.departmentId, filters.teamId], () => {
    if (filters.keyId && !keys.items.some((k) => k.id === filters.keyId && (!filters.teamId || k.teamId === filters.teamId) && (!filters.departmentId || k.departmentId === filters.departmentId))) filters.keyId = ''
  })

  const scope = computed(() => ({
    ...(filters.departmentId && { departmentId: filters.departmentId }),
    ...(filters.teamId && { teamId: filters.teamId }),
    ...(filters.keyId && { keyId: filters.keyId }),
    ...(filters.model && { model: filters.model }),
    ...(filters.provider && { provider: filters.provider }),
  }))
  const requestScope = computed(() => ({
    ...scope.value,
    ...(filters.outcome === 'errors' ? { errors: true } : filters.outcome ? { outcome: filters.outcome as RequestOutcome } : {}),
  }))

  /** Filters by one summary row: its department, team, key, model, provider or day. */
  function filterBy(row: UsageSummaryRow): void {
    if (group.value === 'department') {
      filters.departmentId = row.key
      filters.teamId = ''
      filters.keyId = ''
    } else if (group.value === 'team') {
      filters.teamId = row.key
      filters.keyId = ''
    } else if (group.value === 'key') {
      chosenKey.value = { id: row.key, name: row.label }
      filters.keyId = row.key
    } else if (group.value === 'model') {
      filters.model = row.key
    } else if (group.value === 'provider') {
      filters.provider = row.key
    } else {
      filters.period = 'custom'
      filters.from = row.key.slice(0, 10)
      filters.to = row.key.slice(0, 10)
    }
  }

  /** The choices of the filters. */
  function loadChoices(): void {
    void departments.load()
    void teams.load()
    if (canListKeys.value) void keys.load()
    if (auth.isGatewayAdmin && !providers.loaded) void providers.load()
  }

  // The filter bar takes `query` as it is, with its refs.
  return reactive({ query: markRaw(query), filters, view, group, chips, ask, dates, scope, requestScope, filterBy, loadChoices })
}
