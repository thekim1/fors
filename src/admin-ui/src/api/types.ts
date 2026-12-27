/**
 * The admin API's types, under the names the admin UI uses. They are generated from the API (generated.ts); here are only the UI's
 * names, types narrower than the API declares, and what its description leaves out: sign-in and setup, list filters and error
 * bodies. After a change of the API's records, run scripts/Update-ApiTypes.ps1.
 */
import type * as Api from './generated'

export type {
  AttachmentPolicy, AttentionItem, AttentionKind, AttentionSeverity, BudgetPeriod, BudgetScope, BudgetUnit,
  CircuitRequest, CircuitState, ConditionError, ConfigImportResult, ContentGuardPolicy, DataResidency,
  DepartmentEmailRequest, DiscoveredModel, DrainRequest, EmailFailure, EmailSecurity, EmailSettingsRequest, EmailTestRequest, HandbookFile, HandbookIndex, HandbookSearchHit, ImpactKey, ImpactUse, IntegrationRequest, IntegrationRole, IsoDateTime,
  KeyRotationMode, KeyStatus, ModelKind, NotificationTopic, ParameterProfile, PiiCategory, PiiFilterMode, PiiPolicy, PiiSettingsRequest, PiiTestRequest, PriceMode, PriceRates,
  ProviderAuthMode, ProviderFailureCause, ProviderStatus, ProviderType, ReplaceModelRequest, ReplacedKey,
  RequestOutcome, RequestPolicy, RoutingRuleReorderRequest, RoutingScope, RuleProblem, StatsBucket, TargetProblem,
  UnlistedModelUse, UnlistedSeverity, UsageSummaryRow,
} from './generated'

export {
  ATTACHMENT_POLICY_VALUES as ATTACHMENT_POLICIES,
  BUDGET_SCOPE_VALUES as BUDGET_SCOPES,
  CIRCUIT_STATE_VALUES as CIRCUIT_STATES,
  CONTENT_GUARD_POLICY_VALUES as CONTENT_GUARD_POLICIES,
  DATA_RESIDENCY_VALUES as DATA_RESIDENCIES,
  INTEGRATION_ROLE_VALUES as INTEGRATION_ROLES,
  KEY_ROTATION_MODE_VALUES as KEY_ROTATION_MODES,
  KEY_STATUS_VALUES as KEY_STATUSES,
  MODEL_KIND_VALUES as MODEL_KINDS,
  NOTIFICATION_TOPIC_VALUES as NOTIFICATION_TOPICS,
  PARAMETER_PROFILE_VALUES as PARAMETER_PROFILES,
  PII_CATEGORY_VALUES as PII_CATEGORIES,
  PII_POLICY_VALUES as PII_POLICIES,
  PROVIDER_AUTH_MODE_VALUES as PROVIDER_AUTH_MODES,
  PROVIDER_CAPABILITIES_VALUES as PROVIDER_CAPABILITIES,
  PROVIDER_STATUS_VALUES as PROVIDER_STATUSES,
  PROVIDER_TYPE_VALUES as PROVIDER_TYPES,
  REQUEST_OUTCOME_VALUES as REQUEST_OUTCOMES,
  ROUTING_SCOPE_VALUES as ROUTING_SCOPES,
} from './generated'

type IsoDateTime = Api.IsoDateTime

/** T with these fields always sent: the API has a default for them, and an update without them would silently set it. */
type Sent<T, K extends keyof T> = Omit<T, K> & { [P in K]-?: NonNullable<T[P]> }

/** T with some fields narrower than the API declares them. */
type Narrow<T, F extends { [P in keyof F]: P extends keyof T ? T[P] : never }> = Omit<T, keyof F> & F

// ---------- Lists the API does not describe, or in the order they are shown ----------
/** Shortest first. */
export const BUDGET_PERIODS = ['Hourly', 'Daily', 'Weekly', 'Monthly', 'Quarterly', 'Yearly'] as const satisfies readonly Api.BudgetPeriod[]

export const HEALTH_STATUSES = ['Healthy', 'Degraded', 'Unhealthy'] as const
export type HealthStatus = (typeof HEALTH_STATUSES)[number]

export const ROLES = ['gateway-admin', 'department-admin', 'viewer', 'team-admin'] as const
export type Role = (typeof ROLES)[number]

// ---------- Errors ----------
export interface ProblemDetails {
  type?: string
  title?: string
  status?: number
  detail?: string
  instance?: string
  errors?: Record<string, string[]>
  [extension: string]: unknown
}

/** The 409 problem returned when deleting a team/department that still has routing rules and no choice was given. */
export interface ScopedRulesProblem extends ProblemDetails {
  code: 'routing_rules_scoped'
  choices: RoutingRulesChoice[]
  rules: { id: string; name: string; isEnabled: boolean }[]
}

/** The 409 problem returned when routes or routing rules still use what is being changed. */
export interface InUseProblem extends ProblemDetails {
  code: 'in_use'
  routes: { id: string; name: string }[]
  routingRules: { id: string; name: string }[]
}

/** The 409 problem returned when what a form shows was changed after it was opened. */
export interface ChangedProblem extends ProblemDetails {
  code: 'changed_meanwhile'
  /** Who changed it and when, for gateway admins and when the audit log knows. */
  changedBy?: string
  changedAt?: string
}

/** The 409 problem returned when a model gets a name another provider has, and the request did not confirm it. */
export interface SharedNameProblem extends ProblemDetails {
  code: 'model_name_shared'
  name: string
  /** What clients must call the two models by, provider/name. */
  existing: string
  added: string
  /** Rules and keys that use the plain name; they follow to `existing`. */
  routingRules: string[]
  keys: number
}

// ---------- BFF ----------
export interface BffUser {
  isAuthenticated: boolean
  /** The running Fors release (for example 0.14.0; 0.0.0-local for a local build), after sign-in only; shown under Your access. */
  version?: string | null
  /** ASP.NET Core environment name of the admin API, for example Development or Production. */
  environment?: string
  name: string | null
  email: string | null
  roles: string[]
  departmentCodes: string[]
  /** Where each department code came from: the department claim, or a member group of the department. */
  departmentSources?: { code: string; source: 'claim' | 'group' }[]
  /** Team codes of a team admin: the teams whose keys they manage. */
  teamCodes?: string[]
  sessionExpiresAt: IsoDateTime | null
  /** The session's absolute end (Admin:MaxSessionHours after sign-in); extending never goes past it. */
  sessionLimitAt?: IsoDateTime | null
  /** Whether the admin API has a usable identity provider; false: a sign-in is refused (409 sign_in_not_configured). */
  signIn?: { configured: boolean }
  /** Whether setup mode is open (first run or re-open): the sign-in page then offers the setup wizard at /setup. */
  setup?: { open: boolean }
}

export type Branding = Api.BrandingDto

// ---------- Sign-in values and setup mode (docs/admin-api.md, "Setup mode") ----------
/** Where an effective sign-in value comes from: the deployment's Oidc:* (wins, locked), the database (set in setup mode), or the default. */
export type SignInValueSource = 'deployment' | 'wizard' | 'default'

export interface SignInValue<T> {
  value: T
  source: SignInValueSource
  /** The deployment sets it: setup mode shows it and cannot change it. */
  locked: boolean
}

/** The client secret as the API shows it: never the value. `unreadable`: one is stored that the key ring cannot read. */
export interface SignInSecretStatus {
  set: boolean
  source: SignInValueSource
  setAt: IsoDateTime | null
  /** `yyyy-mm-dd`, a reminder entered with a stored secret; null for a deployment secret. */
  expiresOn: string | null
  unreadable: boolean
  locked: boolean
}

/** The admin console's sign-in values (GET /api/settings/sign-in, and `signIn` of the setup state). */
export interface SignInSettings {
  authority: SignInValue<string | null>
  clientId: SignInValue<string>
  clientSecret: SignInSecretStatus
  roleClaim: SignInValue<string>
  departmentClaim: SignInValue<string>
  teamClaim: SignInValue<string>
  groupClaim: SignInValue<string>
  extraScopes: SignInValue<string[]>
  /** When the stored values last changed. */
  updatedAt: IsoDateTime | null
}

/** The sign-in values setup mode sends and stores, without the secret: null is "not set here" (the deployment's or the default). */
export interface SignInWizardValues {
  authority: string | null
  clientId: string | null
  roleClaim: string | null
  departmentClaim: string | null
  teamClaim: string | null
  groupClaim: string | null
  extraScopes: string[] | null
  /** `yyyy-mm-dd`. */
  clientSecretExpiresOn: string | null
}

/** POST /bff/setup/test. `clientSecret`: null tests with the stored one, "" without one (a public client), a value with that value. */
export interface SetupValuesRequest extends SignInWizardValues {
  clientSecret: string | null
}

/** POST /bff/setup/complete: the tested values exactly (the secret is taken from the test) and the test's id. */
export interface SetupCompleteRequest extends SignInWizardValues {
  testId: string
}

export interface SetupSessionStarted {
  expiresAt: IsoDateTime
  setupEndsAt: IsoDateTime
}

export interface SetupTestStarted {
  testId: string
  authorizeUrl: string
  expiresAt: IsoDateTime
}

export type SetupTestStatus = 'pending' | 'passed' | 'failed' | 'incomplete'

/** Where a test's client secret came from; completing stores it only when it was typed (`removed` deletes the stored one). */
export type SetupSecretSource = 'deployment' | 'typed' | 'stored' | 'removed' | 'none'

/** The tested person as the sign-in's claim mapping saw them; lists hold at most 100 entries, `groupCount` is the whole count. */
export interface SetupTestResult {
  subject: string
  name: string | null
  roles: string[]
  groups: string[]
  groupCount: number
  departmentCodes: string[]
  teamCodes: string[]
  isGatewayAdmin: boolean
  /** The claim names the test read. */
  claimsRead: { role: string; group: string; department: string; team: string }
}

export interface SetupTest {
  testId: string
  status: SetupTestStatus
  /** Why it failed (a SetupTestReasons code); null when it passed or has not finished. */
  reason: string | null
  startedAt: IsoDateTime
  expiresAt: IsoDateTime
  /** The tested values as sent, without the secret; null when the key ring cannot read the test. */
  values: SignInWizardValues | null
  clientSecret: SetupSecretSource | null
  result: SetupTestResult | null
}

/** GET /bff/setup/state. */
export interface SetupState {
  kind: 'first_run' | 'reopen'
  /** When the opening ends (setup closes). */
  endsAt: IsoDateTime
  sessionExpiresAt: IsoDateTime
  signIn: SignInSettings
  /** The addresses to register at the identity provider. */
  redirectUris: { signIn: string; signOutCallback: string }
  /** The groups the deployment maps to gateway-admin (Oidc:RoleGroups:gateway-admin). */
  gatewayAdminGroups: string[]
  latestTest: SetupTest | null
}

// ---------- Organisation ----------
export type Department = Api.DepartmentDto
export type CreateDepartmentRequest = Api.DepartmentRequest
export type UpdateDepartmentRequest = Sent<Api.DepartmentRequest, 'isActive'>
export type Team = Api.TeamDto
export type CreateTeamRequest = Api.TeamRequest
/** The API ignores a department here: a team is not moved. */
export type UpdateTeamRequest = Sent<Omit<Api.TeamRequest, 'departmentId'>, 'isActive'>

// ---------- Virtual keys ----------
export type VirtualKey = Api.KeyDto
export type CreateKeyRequest = Api.KeyRequest
export type CreateKeyResponse = Api.KeyCreatedDto
/** What an update cannot change is left out: the team, the integration and the role in it. */
export type UpdateKeyRequest = Sent<Omit<Api.KeyRequest, 'teamId' | 'integrationId' | 'integrationRole'>, 'isEnabled'>
export type RotateKeyRequest = Sent<Api.RotateRequest, 'mode'>
export type RotateKeyResponse = Api.KeyRotatedDto

export interface KeyFilter {
  teamId?: string
  departmentId?: string
  status?: Api.KeyStatus
  integrationId?: string
}

// ---------- Integrations ----------
export type Integration = Api.IntegrationDto
export type IntegrationPreset = Api.IntegrationPresetDto
export type ImportedKeyState = Api.ProvisionedKeyState
export type ImportedKey = Api.ImportedKeyDto
export type IntegrationImportResult = Api.IntegrationImportDto
export type IntegrationOptions = Api.IntegrationOptionsDto

// ---------- Data API access ----------
/** Data API permissions (consumer classes); the order is the canonical one the API stores them in. */
export const DATA_PERMISSIONS = ['usage.aggregate', 'usage.detail', 'security.read', 'catalog.read'] as const
export type DataPermission = (typeof DATA_PERMISSIONS)[number]
export type DataAccessSettings = Narrow<Api.DataAccessDto, { permissions: DataPermission[] }>
export type DataApiKey = Narrow<Api.DataApiKeyDto, { permissions: DataPermission[] }>
export type DataApiKeyRequest = Narrow<Api.DataApiKeyRequest, { permissions: DataPermission[] }>
export type CreateDataApiKeyResponse = Narrow<Api.DataApiKeyCreatedDto, { key: DataApiKey }>

// ---------- Providers, models, routes ----------
export type ProviderCapability = Api.ProviderCapabilities
export type Provider = Api.ProviderDto
export type ProviderRequest = Sent<Api.ProviderRequest, 'timeoutSeconds' | 'isEnabled'>
export type Price = Api.PriceDto
export type NewPrice = Api.PriceRequest
/** A price the provider or a price list suggests. */
export type DiscoveredPrice = Api.PriceRates
export type Model = Api.ModelDto
export type CreateModelRequest = Sent<Api.ModelRequest, 'isEnabled'>
/** What an update cannot change is left out: the provider, prices (added on their own) and the provider's retirement date. */
export type UpdateModelRequest = Sent<Omit<Api.ModelRequest, 'providerId' | 'price' | 'providerRetiresOn'>, 'isEnabled'>
export type UnlistedModel = Api.UnlistedModelDto
export type DiscoveryResult = Api.DiscoveryResultDto
export type ReplaceModelResult = Api.ReplaceModelResultDto
export type ModelAvailabilityStatus = Api.ModelAvailabilityStatusDto
export type Impact = Api.ImpactDto
export type RouteTarget = Api.RouteTargetDto
export type Route = Api.RouteDto
export type RouteTargetRequest = Api.TargetRequest
export type RouteRequest = Sent<Api.RouteRequest, 'isEnabled'>

// ---------- Budgets, alerts and settings ----------
export type Budget = Api.BudgetDto
export type BudgetRequest = Sent<Api.BudgetRequest, 'isActive'>
export type BudgetAlert = Api.AlertDto

export interface BudgetFilter {
  scope?: Api.BudgetScope
  scopeId?: string
}

export type ObservedConnection = Api.ObservedConnectionDto
export type NetworkSettings = Api.NetworkSettingsDto
export type PiiSettings = Api.PiiSettingsDto
export type PiiFilter = Api.PiiFilterDto
export type PiiTestResult = Api.PiiTestDto
export type LatestRelease = Api.LatestReleaseDto
export type ModelPriceSync = Api.ModelListSyncDto
export type VersionInfo = Api.VersionInfoDto
export type AlertSettings = Narrow<Api.AlertSettingsDto, { format: 'Json' | 'Teams' | 'Slack' | null }>
export type AlertTest = Api.AlertTestDto
export type EmailSettings = Api.EmailSettingsDto
export type EmailRecipients = Api.EmailRecipientsDto
export type EmailTest = Api.EmailTestDto
export type DepartmentEmail = Api.DepartmentEmailDto
export type RequestLogSettings = Api.RequestLogSettingsDto
export type RetentionSettings = Api.RetentionSettingsDto

// ---------- Usage ----------
export interface Paged<T> {
  items: T[]
  total: number
}

export type MissingCosts = Api.MissingCostsDto
export type MissingCostModel = Api.MissingCostModelDto
export type MissingCostsFilled = Api.MissingCostsFilledDto
export type UsageSummary = Api.UsageSummaryDto
export type UsageRequest = Api.UsageRequestDto
export type LatencyStats = Api.LatencyStatsDto
export type UsageMetricsTotals = Api.UsageMetricsTotalsDto
export type UsageMetricsBucket = Api.UsageMetricsBucketDto
export type UsageModelSeries = Api.UsageModelSeriesDto
export type UsageMetrics = Narrow<Api.UsageMetricsDto, { bucket: 'hour' | 'day' }>

export const USAGE_GROUP_BY = ['department', 'team', 'key', 'model', 'provider', 'day'] as const
export type UsageGroupBy = (typeof USAGE_GROUP_BY)[number]

export interface UsageSummaryQuery {
  from?: string
  to?: string
  groupBy?: UsageGroupBy
  departmentId?: string
  teamId?: string
  keyId?: string
  model?: string
  provider?: string
}

/** What the export is limited to: the summary's filters. */
export type UsageExportQuery = Omit<UsageSummaryQuery, 'groupBy'>

export interface UsageRequestsQuery {
  from?: string
  to?: string
  keyId?: string
  teamId?: string
  departmentId?: string
  /** The requested model. */
  model?: string
  /** The provider's name; `-` for requests no provider handled. */
  provider?: string
  outcome?: Api.RequestOutcome
  /** Only requests that did not succeed. */
  errors?: boolean
  page?: number
  pageSize?: number
}

/** The endpoints usage is recorded for, in the order they are shown. */
export type GatewayEndpointName = Exclude<Api.GatewayEndpoint, 'Models' | 'Context'>
export const GATEWAY_ENDPOINTS = [
  'ChatCompletions',
  'Responses',
  'AnthropicMessages',
  'Embeddings',
  'AudioTranscriptions',
  'AudioTranslations',
  'Realtime',
  'RealtimeTranslations',
  'ImageGenerations',
  'ImageEdits',
  'AnthropicCountTokens',
  'Rerank',
  'AudioSpeech',
  'DocumentConversion',
  'SystemOne',
  'Forecast',
  'RealtimeGdm',
] as const satisfies readonly GatewayEndpointName[]

export const METRICS_BUCKETS = ['auto', 'hour', 'day'] as const
export type MetricsBucket = (typeof METRICS_BUCKETS)[number]

export interface UsageMetricsQuery {
  from?: string
  to?: string
  bucket?: MetricsBucket
  departmentId?: string
  teamId?: string
  keyId?: string
  model?: string
  provider?: string
  outcome?: Api.RequestOutcome
  /** Everything that did not succeed. */
  errors?: boolean
  endpoint?: GatewayEndpointName
}

// ---------- PII incidents ----------
/** The policies that can be applied to a request with PII (a key with `Off` is never scanned). */
export type PiiAction = Exclude<Api.PiiPolicy, 'Off'>
export type PiiFinding = Api.PiiFindingDto
export type PiiHint = Exclude<Api.PiiHints, 'None'>
export type PiiIncident = Narrow<Api.PiiIncidentDto, { action: PiiAction; hints: PiiHint[] }>
export type PiiIncidentReport = Narrow<Api.PiiIncidentReportDto, { items: PiiIncident[]; actions: { action: PiiAction; requests: number }[] }>

export interface PiiIncidentsQuery {
  from?: string
  to?: string
  keyId?: string
  teamId?: string
  departmentId?: string
  /** A built-in category or a filter’s name. */
  category?: string
  action?: PiiAction
  page?: number
  pageSize?: number
}

// ---------- Catalogue ----------
export type CatalogRoute = Api.CatalogRouteDto
export type CatalogModel = Api.CatalogModelDto
export type Catalog = Api.CatalogDto

// ---------- Operations ----------
export type HealthComponent = Narrow<Api.ComponentHealthDto, { status: HealthStatus }>
export type OpsProviderHealth = Api.ProviderHealthDto
export type ProviderRank = Api.ProviderRankDto
export type ProviderBucket = Api.ProviderBucketDto
export type ProviderStability = Api.ProviderStabilityDto
export type OpsHealth = Narrow<Api.OpsHealthDto, { components: HealthComponent[] }>
export type AuditEntry = Api.AuditEntryDto
/** What an audit entry can be about: AuditEntities in the backend, which a test there compares with this list. */
export const AUDIT_ENTITIES = [
  'Department', 'Team', 'VirtualKey', 'Integration', 'DataApiKey', 'Provider', 'Model', 'Route', 'RoutingRule', 'Budget', 'Alert', 'Settings', 'Config',
  'Keys', 'Usage',
] as const

export interface ProviderStatsQuery {
  from?: IsoDateTime
  to?: IsoDateTime
  bucket?: 'hour' | 'day'
}

/** Config export document – treated as opaque JSON by the UI. */
export type ConfigDocument = Record<string, unknown>

export interface AuditQuery {
  page?: number
  pageSize?: number
  entityType?: string
  /** Who made the entries: the sign-in subject, or part of the recorded name or e-mail. */
  actor?: string
}

// ---------- Routing rules ----------
/** What to do with a team's or department's routing rules when it is deleted. */
export const ROUTING_RULES_CHOICES = ['delete', 'deactivate'] as const
export type RoutingRulesChoice = (typeof ROUTING_RULES_CHOICES)[number]
export type RuleOutcome = 'Matched' | 'NotMatched' | 'Skipped'
export type RuleTarget = Api.RuleTargetView
export type RuleOwner = Api.RuleOwnerView
export type RoutingRule = Narrow<Api.RuleView, { scope: Api.RoutingScope }>
export type RoutingRuleRequest = Sent<Api.RoutingRuleRequest, 'scopeIds' | 'isEnabled' | 'priority' | 'chain' | 'fallbacks'> & { targets: RuleTarget[] }
export type RoutingRuleReassignRequest = Sent<Api.RoutingRuleReassignRequest, 'scopeIds' | 'enable'>
export type ConditionCheck = Api.ConditionCheckResult
export type RoutingRuleTestRequest = Api.RoutingRuleTestRequest
export type RuleTraceEntry = Api.TraceView
export type RuleEvaluation = Narrow<Api.RuleEvaluationView, { scope: Api.RoutingScope; outcome: RuleOutcome }>
export type RoutingRuleTestResult = Narrow<Api.RuleTestResult, { evaluation: RuleEvaluation[] }>

export interface RoutingRuleFilter {
  scope?: Api.RoutingScope
  scopeId?: string
  orphaned?: boolean
}
