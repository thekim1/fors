import { defineStore } from 'pinia'
import { api } from '@/api'
import type { Paged, PiiIncidentReport, PiiIncidentsQuery, UsageExportQuery, UsageMetrics, UsageMetricsQuery, UsageRequest, UsageRequestsQuery, UsageSummary, UsageSummaryQuery } from '@/api/types'
import { useLoadable } from './loadable'

export const useUsageStore = defineStore('usage', () => {
  const summary = useLoadable<UsageSummary | null>(null)
  const requests = useLoadable<Paged<UsageRequest>>({ items: [], total: 0 })
  const piiIncidents = useLoadable<PiiIncidentReport | null>(null)
  const metrics = useLoadable<UsageMetrics | null>(null)

  const loadSummary = (query: UsageSummaryQuery) => summary.run(() => api.usage.summary(query))
  const loadRequests = (query: UsageRequestsQuery) => requests.run(() => api.usage.requests(query))
  const loadMetrics = (query: UsageMetricsQuery) => metrics.run(() => api.usage.metrics(query))
  const loadPiiIncidents = (query: PiiIncidentsQuery) => piiIncidents.run(() => api.usage.piiIncidents(query))
  const lookup = (requestId: string) => api.usage.request(requestId)
  const exportCsvUrl = (query: UsageExportQuery) => api.usage.exportCsvUrl(query)

  return {
    summary: summary.data,
    summaryLoading: summary.loading,
    summaryError: summary.error,
    requests: requests.data,
    requestsLoading: requests.loading,
    requestsError: requests.error,
    requestsLoaded: requests.loaded,
    piiIncidents: piiIncidents.data,
    piiIncidentsLoading: piiIncidents.loading,
    piiIncidentsError: piiIncidents.error,
    metrics: metrics.data,
    metricsLoading: metrics.loading,
    metricsError: metrics.error,
    loadSummary,
    loadMetrics,
    loadPiiIncidents,
    loadRequests,
    lookup,
    exportCsvUrl,
  }
})
