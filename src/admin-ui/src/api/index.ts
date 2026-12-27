import { buildUrl, http, postLogout, request } from './client'
import type {
  AlertSettings,
  AlertTest,
  AttentionItem,
  AuditEntry,
  AuditQuery,
  BffUser,
  Branding,
  Budget,
  BudgetAlert,
  BudgetFilter,
  BudgetRequest,
  Catalog,
  CircuitState,
  ConditionCheck,
  ConfigDocument,
  ConfigImportResult,
  CreateDataApiKeyResponse,
  CreateDepartmentRequest,
  CreateKeyRequest,
  CreateKeyResponse,
  CreateModelRequest,
  CreateTeamRequest,
  DataAccessSettings,
  DataApiKey,
  DataApiKeyRequest,
  Department,
  DepartmentEmail,
  DepartmentEmailRequest,
  DiscoveryResult,
  EmailSettings,
  EmailSettingsRequest,
  EmailTest,
  EmailTestRequest,
  HandbookIndex,
  HandbookSearchHit,
  Impact,
  Integration,
  IntegrationImportResult,
  IntegrationOptions,
  IntegrationPreset,
  IntegrationRequest,
  NetworkSettings,
  PiiSettings,
  PiiSettingsRequest,
  PiiTestRequest,
  PiiTestResult,
  RequestLogSettings,
  RetentionSettings,
  KeyFilter,
  Model,
  MissingCosts,
  MissingCostsFilled,
  ModelAvailabilityStatus,
  ModelPriceSync,
  ReplaceModelRequest,
  ReplaceModelResult,
  UnlistedModel,
  NewPrice,
  OpsHealth,
  Paged,
  PiiIncidentReport,
  PiiIncidentsQuery,
  Price,
  Provider,
  ProviderRequest,
  ProviderStability,
  ProviderStatsQuery,
  RotateKeyRequest,
  RotateKeyResponse,
  Route,
  RouteRequest,
  RoutingRule,
  RoutingRuleFilter,
  RoutingRuleReassignRequest,
  RoutingRuleReorderRequest,
  RoutingRuleRequest,
  RoutingRuleTestRequest,
  RoutingRuleTestResult,
  RoutingRulesChoice,
  SetupCompleteRequest,
  SetupSessionStarted,
  SetupState,
  SetupTestStarted,
  SetupValuesRequest,
  SignInSettings,
  Team,
  UpdateDepartmentRequest,
  UpdateKeyRequest,
  UpdateModelRequest,
  UpdateTeamRequest,
  UsageRequest,
  UsageRequestsQuery,
  UsageSummary,
  UsageSummaryQuery,
  UsageMetrics,
  UsageExportQuery,
  UsageMetricsQuery,
  VersionInfo,
  VirtualKey,
} from './types'

const id = (value: string) => encodeURIComponent(value)

export const api = {
  bff: {
    user: () => http.get<BffUser>('/bff/user'),
    logout: () => postLogout(),
    extendSession: () => http.post<{ sessionExpiresAt: string; sessionLimitAt: string | null }>('/bff/session/extend'),
    loginUrl: (returnUrl: string) => buildUrl('/bff/login', { returnUrl }),
    branding: () => http.get<Branding>('/bff/branding'),
  },
  /**
   * Setup mode (docs/admin-api.md, "Setup mode"): anonymous, 404 while setup is closed. A 401 is the setup session's
   * (`setup_session_required`), never the admin session's. The code and a typed client secret go only in these bodies.
   */
  setup: {
    session: (code: string) => request<SetupSessionStarted>('POST', '/bff/setup/session', { body: { code }, ownSession: true }),
    state: () => request<SetupState>('GET', '/bff/setup/state', { ownSession: true }),
    test: (body: SetupValuesRequest) => request<SetupTestStarted>('POST', '/bff/setup/test', { body, ownSession: true }),
    complete: (body: SetupCompleteRequest) => request<{ signInUrl: string }>('POST', '/bff/setup/complete', { body, ownSession: true }),
  },
  departments: {
    list: () => http.get<Department[]>('/api/departments'),
    create: (body: CreateDepartmentRequest) => http.post<Department>('/api/departments', body),
    update: (deptId: string, body: UpdateDepartmentRequest) =>
      http.put<Department>(`/api/departments/${id(deptId)}`, body),
    /** `routingRules` is required when the department has routing rules (the API answers 409 with the list otherwise). */
    remove: (deptId: string, routingRules?: RoutingRulesChoice) =>
      http.del(buildUrl(`/api/departments/${id(deptId)}`, { routingRules })),
    email: (deptId: string) => http.get<DepartmentEmail>(`/api/departments/${id(deptId)}/email`),
    updateEmail: (deptId: string, body: DepartmentEmailRequest) => http.put<DepartmentEmail>(`/api/departments/${id(deptId)}/email`, body),
  },
  teams: {
    list: (departmentId?: string) => http.get<Team[]>('/api/teams', { departmentId }),
    create: (body: CreateTeamRequest) => http.post<Team>('/api/teams', body),
    update: (teamId: string, body: UpdateTeamRequest) => http.put<Team>(`/api/teams/${id(teamId)}`, body),
    /** `routingRules` is required when the team has routing rules (the API answers 409 with the list otherwise). */
    remove: (teamId: string, routingRules?: RoutingRulesChoice) => http.del(buildUrl(`/api/teams/${id(teamId)}`, { routingRules })),
  },
  keys: {
    list: (filter: KeyFilter = {}) => http.get<VirtualKey[]>('/api/keys', { ...filter }),
    get: (keyId: string) => http.get<VirtualKey>(`/api/keys/${id(keyId)}`),
    create: (body: CreateKeyRequest) => http.post<CreateKeyResponse>('/api/keys', body),
    update: (keyId: string, body: UpdateKeyRequest) => http.put<VirtualKey>(`/api/keys/${id(keyId)}`, body),
    rotate: (keyId: string, body: RotateKeyRequest) => http.post<RotateKeyResponse>(`/api/keys/${id(keyId)}/rotate`, body),
    revoke: (keyId: string) => http.post<VirtualKey>(`/api/keys/${id(keyId)}/revoke`),
    /** gateway-admin only. Every call is written to the audit log. */
    reveal: (keyId: string, purpose: 'Reveal' | 'Copy') =>
      http.post<{ secret: string }>(`/api/keys/${id(keyId)}/reveal`, { purpose }),
  },
  /** Listed by every key manager (to assign a key); changed by gateway admins only. */
  integrations: {
    list: () => http.get<Integration[]>('/api/integrations'),
    options: () => http.get<IntegrationOptions>('/api/integrations/options'),
    create: (body: IntegrationRequest) => http.post<Integration>('/api/integrations', body),
    update: (integrationId: string, body: IntegrationRequest) => http.put<Integration>(`/api/integrations/${id(integrationId)}`, body),
    presets: () => http.get<IntegrationPreset[]>('/api/integrations/presets'),
    /** What importing the manifest would create; nothing is saved. */
    previewImport: (manifest: string) => http.post<IntegrationImportResult>('/api/integrations/import/preview', { manifest }),
    /** Creates what the manifest declares and is missing; the answer holds new keys' secrets, once. */
    import: (manifest: string) => http.post<IntegrationImportResult>('/api/integrations/import', { manifest }),
    /** Only an integration whose keys are all revoked can be deleted. */
    remove: (integrationId: string) => http.del(`/api/integrations/${id(integrationId)}`),
  },
  /** gateway-admin only. Data API keys; the secret is only in the create response. */
  dataAccess: {
    settings: () => http.get<DataAccessSettings>('/api/data-access'),
    list: () => http.get<DataApiKey[]>('/api/data-access/keys'),
    create: (body: DataApiKeyRequest) => http.post<CreateDataApiKeyResponse>('/api/data-access/keys', body),
    update: (keyId: string, body: DataApiKeyRequest) => http.put<DataApiKey>(`/api/data-access/keys/${id(keyId)}`, body),
    revoke: (keyId: string) => http.post<DataApiKey>(`/api/data-access/keys/${id(keyId)}/revoke`),
    /** Only revoked or expired keys can be deleted. */
    remove: (keyId: string) => http.del(`/api/data-access/keys/${id(keyId)}`),
  },
  providers: {
    list: () => http.get<Provider[]>('/api/providers'),
    create: (body: ProviderRequest) => http.post<Provider>('/api/providers', body),
    update: (providerId: string, body: ProviderRequest) =>
      http.put<Provider>(`/api/providers/${id(providerId)}`, body),
    drain: (providerId: string, drained: boolean) =>
      http.post<Provider>(`/api/providers/${id(providerId)}/drain`, { drained }),
    remove: (providerId: string, deleteModels = false) =>
      http.del(buildUrl(`/api/providers/${id(providerId)}`, { deleteModels: deleteModels || undefined })),
    /** What uses the provider's models, and what stops without them. */
    impact: (providerId: string) => http.get<Impact>(`/api/providers/${id(providerId)}/impact`),
    discoverModels: (providerId: string) => http.post<DiscoveryResult>(`/api/providers/${id(providerId)}/discover-models`, {}),
  },
  models: {
    list: () => http.get<Model[]>('/api/models'),
    create: (body: CreateModelRequest) => http.post<Model>('/api/models', body),
    update: (modelId: string, body: UpdateModelRequest) => http.put<Model>(`/api/models/${id(modelId)}`, body),
    remove: (modelId: string) => http.del(`/api/models/${id(modelId)}`),
    /** What uses the model, and what stops without it. */
    impact: (modelId: string) => http.get<Impact>(`/api/models/${id(modelId)}/impact`),
    prices: (modelId: string) => http.get<Price[]>(`/api/models/${id(modelId)}/prices`),
    addPrice: (modelId: string, body: NewPrice) => http.post<Price>(`/api/models/${id(modelId)}/prices`, body),
    /** Models their provider no longer lists, most severe first (docs/model-availability.md). */
    unlisted: () => http.get<UnlistedModel[]>('/api/models/unlisted'),
    acknowledgeUnlisted: (modelId: string, acknowledged: boolean) =>
      http.post<UnlistedModel>(`/api/models/${id(modelId)}/acknowledge-unlisted`, { acknowledged }),
    replace: (modelId: string, body: ReplaceModelRequest) => http.post<ReplaceModelResult>(`/api/models/${id(modelId)}/replace`, body),
    setEnabled: (modelId: string, enabled: boolean) => http.post<Model>(`/api/models/${id(modelId)}/enabled`, { enabled }),
  },
  routes: {
    list: () => http.get<Route[]>('/api/routes'),
    create: (body: RouteRequest) => http.post<Route>('/api/routes', body),
    update: (routeId: string, body: RouteRequest) => http.put<Route>(`/api/routes/${id(routeId)}`, body),
    remove: (routeId: string) => http.del(`/api/routes/${id(routeId)}`),
  },
  routingRules: {
    list: (filter: RoutingRuleFilter = {}) => http.get<RoutingRule[]>('/api/routing-rules', { ...filter }),
    get: (ruleId: string) => http.get<RoutingRule>(`/api/routing-rules/${id(ruleId)}`),
    create: (body: RoutingRuleRequest) => http.post<RoutingRule>('/api/routing-rules', body),
    update: (ruleId: string, body: RoutingRuleRequest) => http.put<RoutingRule>(`/api/routing-rules/${id(ruleId)}`, body),
    remove: (ruleId: string) => http.del(`/api/routing-rules/${id(ruleId)}`),
    /** The on/off switch. Turning a rule on fails (400, with the reason) while its owners or models do not exist. */
    setEnabled: (ruleId: string, isEnabled: boolean) => http.put<RoutingRule>(`/api/routing-rules/${id(ruleId)}/enabled`, { isEnabled }),
    /** Attach a rule (for example one deactivated when its last team was deleted) to new owners. */
    reassign: (ruleId: string, body: RoutingRuleReassignRequest) => http.post<RoutingRule>(`/api/routing-rules/${id(ruleId)}/reassign`, body),
    /** Sets the checking order within one scope (all key rules, all team rules, ...); returns the reordered rules. */
    reorder: (body: RoutingRuleReorderRequest) => http.post<RoutingRule[]>('/api/routing-rules/reorder', body),
    /** Live validation of a condition while it is typed. */
    validate: (condition: string) => http.post<ConditionCheck>('/api/routing-rules/validate', { condition }),
    /** Dry run against the stored, enabled rules. */
    test: (body: RoutingRuleTestRequest) => http.post<RoutingRuleTestResult>('/api/routing-rules/test', body),
  },
  budgets: {
    list: (filter: BudgetFilter = {}) => http.get<Budget[]>('/api/budgets', { ...filter }),
    create: (body: BudgetRequest) => http.post<Budget>('/api/budgets', body),
    update: (budgetId: string, body: BudgetRequest) => http.put<Budget>(`/api/budgets/${id(budgetId)}`, body),
    remove: (budgetId: string) => http.del(`/api/budgets/${id(budgetId)}`),
  },
  /** Everything that needs a decision, most severe first. */
  attention: { list: () => http.get<AttentionItem[]>('/api/attention') },
  /** The handbook Help shows. */
  handbook: {
    index: () => http.get<HandbookIndex>('/api/handbook'),
    page: (path: string) => http.get<string>(`/api/handbook/files/${path.split('/').map(id).join('/')}`),
    search: (q: string) => http.post<HandbookSearchHit[]>('/api/handbook/search', { q }),
  },
  alerts: {
    list: (acknowledged?: boolean) => http.get<BudgetAlert[]>('/api/alerts', { acknowledged }),
    acknowledge: (alertId: string) => http.post<void>(`/api/alerts/${id(alertId)}/acknowledge`),
  },
  settings: {
    network: () => http.get<NetworkSettings>('/api/settings/network'),
    updateNetwork: (trustedProxies: string[], version: number) => http.put<NetworkSettings>('/api/settings/network', { trustedProxies, version }),
    personalData: () => http.get<PiiSettings>('/api/settings/personal-data'),
    updatePersonalData: (input: PiiSettingsRequest) => http.put<PiiSettings>('/api/settings/personal-data', input),
    testPersonalData: (input: PiiTestRequest) => http.post<PiiTestResult>('/api/settings/personal-data/test', input),
    requestLog: () => http.get<RequestLogSettings>('/api/settings/request-log'),
    updateRequestLog: (logAllRequests: boolean, noTimeLimit: boolean) =>
      http.put<RequestLogSettings>('/api/settings/request-log', { logAllRequests, noTimeLimit }),
    retention: () => http.get<RetentionSettings>('/api/settings/retention'),
    updateRetention: (usageRetentionDays: number, auditRetentionDays: number | null, version: number) =>
      http.put<RetentionSettings>('/api/settings/retention', { usageRetentionDays, auditRetentionDays, version }),
    runRetention: () => http.post<RetentionSettings>('/api/settings/retention/run'),
    alerts: () => http.get<AlertSettings>('/api/settings/alerts'),
    sendTestAlert: () => http.post<AlertTest>('/api/settings/alerts/test'),
    email: () => http.get<EmailSettings>('/api/settings/email'),
    updateEmail: (input: EmailSettingsRequest) => http.put<EmailSettings>('/api/settings/email', input),
    sendTestEmail: (input: EmailTestRequest) => http.post<EmailTest>('/api/settings/email/test', input),
    version: () => http.get<VersionInfo>('/api/settings/version'),
    /** Read only: the sign-in values change only in setup mode. */
    signIn: () => http.get<SignInSettings>('/api/settings/sign-in'),
    modelPrices: () => http.get<ModelPriceSync>('/api/settings/model-prices'),
    runModelPrices: () => http.post<ModelPriceSync>('/api/settings/model-prices/run'),
    modelAvailability: () => http.get<ModelAvailabilityStatus>('/api/settings/model-availability'),
    runModelAvailability: () => http.post<ModelAvailabilityStatus>('/api/settings/model-availability/run'),
    updateBranding: (organisationName: string) => http.put<Branding>('/api/settings/branding', { organisationName }),
    /** `data`: the image, base64-encoded (PNG, JPEG, WebP or SVG, at most 256 KB). */
    uploadLogo: (data: string) => http.put<Branding>('/api/settings/branding/logo', { data }),
    removeLogo: () => http.del<Branding>('/api/settings/branding/logo'),
  },
  usage: {
    summary: (query: UsageSummaryQuery) => http.get<UsageSummary>('/api/usage/summary', { ...query }),
    metrics: (query: UsageMetricsQuery) => http.get<UsageMetrics>('/api/usage/metrics', { ...query }),
    requests: (query: UsageRequestsQuery) => http.get<Paged<UsageRequest>>('/api/usage/requests', { ...query }),
    request: (requestId: string) => http.get<UsageRequest>(`/api/usage/requests/${id(requestId)}`),
    exportCsvUrl: (query: UsageExportQuery) => buildUrl('/api/usage/export.csv', { ...query }),
    /** Requests recorded without a cost because their model had no price, and what they would cost. */
    missingCosts: (query: { from: string; to: string }) => http.get<MissingCosts>('/api/usage/missing-costs', { ...query }),
    fillMissingCosts: (body: { from: string; to: string; modelIds: string[] }) => http.post<MissingCostsFilled>('/api/usage/missing-costs', body),
    piiIncidents: (query: PiiIncidentsQuery) => http.get<PiiIncidentReport>('/api/usage/pii-incidents', { ...query }),
  },
  catalog: {
    get: () => http.get<Catalog>('/api/catalog'),
  },
  ops: {
    health: () => http.get<OpsHealth>('/api/ops/health'),
    providerStats: (query: ProviderStatsQuery) => http.get<ProviderStability>('/api/ops/providers/stats', { ...query }),
    setCircuit: (providerId: string, state: CircuitState) =>
      http.post<void>(`/api/ops/providers/${id(providerId)}/circuit`, { state }),
    invalidateKeyCache: () => http.post<void>('/api/ops/cache/invalidate-keys'),
    exportConfig: () => http.get<ConfigDocument>('/api/ops/config/export'),
    importConfig: (doc: ConfigDocument) => http.post<ConfigImportResult>('/api/ops/config/import', doc),
  },
  audit: {
    list: (query: AuditQuery) => http.get<Paged<AuditEntry>>('/api/audit', { ...query }),
  },
}

export type Api = typeof api
