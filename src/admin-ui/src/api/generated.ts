// Generated from the admin API's OpenAPI document. Do not edit: change the C# record, then run scripts/Update-ApiTypes.ps1.
// The names the admin UI uses, and types narrower than the API declares, are in types.ts.

/** ISO 8601 date-time string. */
export type IsoDateTime = string

export interface AcknowledgeUnlistedRequest {
  acknowledged: boolean
}

/** An alert; for a token quota `SpentTokens`/`LimitTokens` are set and the USD amounts are 0. */
export interface AlertDto {
  id: string
  budgetId: string
  scope: BudgetScope
  scopeName: string
  thresholdPercent: number
  spentUsd: number
  limitUsd: number
  periodStart: IsoDateTime
  timestamp: IsoDateTime
  acknowledged: boolean
  /** Set for token quotas (their USD amounts are 0). */
  spentTokens: number | null
  limitTokens: number | null
}

/** The gateway's alert webhook. `Configured` is null when the gateway does not say (unreachable, or before 0.16.0); `Format`: Json, Teams or Slack. Never the address. */
export interface AlertSettingsDto {
  /** null: the gateway could not be asked. */
  configured: boolean | null
  format: string | null
}

/** Whether the receiver accepted the test alert, and its status code (null: it did not answer). */
export interface AlertTestDto {
  delivered: boolean
  /** The receiver's status code; null when it did not answer. */
  statusCode: number | null
}

export interface AppliedRuleView {
  ruleId: string
  name: string
  fromModel: string
  toModel: string
}

/** Which inline file parts (images, documents, audio, video) a key may send. Files are base64 payloads the PII guard cannot inspect, so keys for very sensitive work can refuse them outright. */
export const ATTACHMENT_POLICY_VALUES = ['Allowed', 'ImagesOnly', 'None'] as const
export type AttachmentPolicy = (typeof ATTACHMENT_POLICY_VALUES)[number]

/** One thing to fix. `Kind` says what `Id` is and which of the other properties are set; the admin UI writes the text and the link (`src/admin-ui/src/utils/attention.ts`). */
export interface AttentionItem {
  kind: AttentionKind
  severity: AttentionSeverity
  id: string
  name: string
  /** The key's team or the model's provider. */
  context: string | null
  message: string | null
  models: string[] | null
  /** Routes and routing rules without a working target. */
  failing: string[] | null
  retiresOn: string | null
  expiresAt: IsoDateTime | null
  alert: AlertDto | null
}

/** What needs attention, in the order items of the same severity are listed (docs/admin-ui.md, <i>Needs attention</i>). */
export const ATTENTION_KIND_VALUES = ['CredentialRejected', 'OutOfCredit', 'CircuitOpen', 'ModelsUnlisted', 'RouteFails', 'RuleFails', 'BudgetAlert', 'EmailFailing', 'KeyExpiring', 'ModelRetiring', 'RuleIgnored', 'RuleMissesModel', 'RuleNeedsOwner', 'ModelsUnpriced'] as const
export type AttentionKind = (typeof ATTENTION_KIND_VALUES)[number]

/** `Critical`: requests fail now. `Warning`: they will, or a decision is due. `Notice`: worth a look. */
export const ATTENTION_SEVERITY_VALUES = ['Notice', 'Warning', 'Critical'] as const
export type AttentionSeverity = (typeof ATTENTION_SEVERITY_VALUES)[number]

export interface AuditEntryDto {
  id: number
  timestamp: IsoDateTime
  actor: string
  action: string
  entityType: string
  entityId: string | null
  details: string | null
  /** Who and from where, as recorded with the entry (older entries have none of these). */
  actorName: string | null
  actorRoles: string | null
  actorDepartments: string | null
  sourceAddress: string | null
  sessionId: string | null
  requestId: string | null
  userAgent: string | null
  /** The name of what was changed: as recorded with the entry, else as it is now; for a budget or alert its owner's. Null when it has none. */
  entityName: string | null
}

/** What the admin console shows as its owner. `LogoUrl`: where to load the logo from (changes with the logo, so it can be cached); null = the built-in icon. */
export interface BrandingDto {
  /** Shown under the product name; empty shows none. */
  organisationName: string
  /** Where to load the logo from; null shows the built-in icon. */
  logoUrl: string | null
  updatedAt: IsoDateTime | null
}

/** The organisation name shown under "Fors" in the menu and on the sign-in page; empty shows none. */
export interface BrandingRequest {
  organisationName: string
}

/** A budget: cost budgets have `LimitUsd`/`SpentUsd`, token quotas `LimitTokens`/`SpentTokens` (their USD fields are 0). */
export interface BudgetDto {
  id: string
  scope: BudgetScope
  scopeId: string
  scopeName: string
  limitUsd: number
  period: BudgetPeriod
  alertThresholds: number[]
  isActive: boolean
  periodStart: IsoDateTime
  periodEnd: IsoDateTime
  spentUsd: number
  percentUsed: number
  /** Token quotas use limitTokens/spentTokens; their USD fields are 0. */
  unit: BudgetUnit
  limitTokens: number
  spentTokens: number
  residency: DataResidency | null
  version: number
}

export const BUDGET_PERIOD_VALUES = ['Daily', 'Weekly', 'Monthly', 'Quarterly', 'Yearly', 'Hourly'] as const
export type BudgetPeriod = (typeof BUDGET_PERIOD_VALUES)[number]

export interface BudgetRequest {
  scope: BudgetScope
  scopeId: string
  limitUsd: number
  period: BudgetPeriod
  alertThresholds: number[]
  isActive?: boolean
  unit?: BudgetUnit
  limitTokens?: number
  residency?: DataResidency | null
  /** The version that was changed, as the last answer gave it. If it is another one by now, nothing is saved: 409 with code changed_meanwhile. Omitted = saved whatever was changed meanwhile. A new item needs none. */
  version?: number | null
}

export const BUDGET_SCOPE_VALUES = ['Department', 'Team', 'VirtualKey'] as const
export type BudgetScope = (typeof BUDGET_SCOPE_VALUES)[number]

/** What a budget counts. */
export const BUDGET_UNIT_VALUES = ['Usd', 'Tokens'] as const
export type BudgetUnit = (typeof BUDGET_UNIT_VALUES)[number]

export interface CatalogDto {
  gatewayBaseUrl: string
  models: CatalogModelDto[]
  routes: CatalogRouteDto[]
}

export interface CatalogModelDto {
  name: string
  kind: ModelKind
  residency: DataResidency
  /** What the model's kind is called for and its provider supports. */
  capabilities: ProviderCapabilities[]
  inputUsdPerMillion: number | null
  outputUsdPerMillion: number | null
  description: string | null
  features: string[] | null
  price: PriceRates | null
}

export interface CatalogRouteDto {
  name: string
  description: string | null
  kind: ModelKind
  residencies: DataResidency[]
  /** What the alias's kind of model is called for and a target's provider supports. */
  capabilities: ProviderCapabilities[]
  inputUsdPerMillion: number | null
  outputUsdPerMillion: number | null
  price: PriceRates | null
}

export interface CircuitRequest {
  state: CircuitState
}

export const CIRCUIT_STATE_VALUES = ['Closed', 'Open'] as const
export type CircuitState = (typeof CIRCUIT_STATE_VALUES)[number]

export interface ComponentHealthDto {
  name: string
  status: string
  description: string
}

export interface ConditionCheckRequest {
  condition?: string | null
}

export interface ConditionCheckResult {
  valid: boolean
  errors: ConditionError[]
  /** Variables the condition uses. */
  variables: string[]
  /** Every variable a condition may use. */
  available: VariableView[]
}

export interface ConditionError {
  position: number
  length: number
  message: string
}

export interface ConfigDocument {
  providers: ConfigProvider[]
  models: ConfigModel[]
  routes: ConfigRoute[]
  schemaVersion?: number
  routingRules?: ConfigRoutingRule[] | null
}

export interface ConfigImportResult {
  created: number
  updated: number
  skipped: number
}

export interface ConfigModel {
  providerName: string
  configuration: ModelRequest
  prices: PriceRequest[]
}

export interface ConfigProvider {
  configuration: ProviderRequest
  credentialEnvironment?: string | null
}

export interface ConfigRoute {
  name: string
  kind: ModelKind
  targets: ConfigTarget[]
  description?: string | null
  isEnabled?: boolean
}

/** A global routing rule. Rules scoped to a key, team or department are not transferred: their ids differ between environments. */
export interface ConfigRoutingRule {
  name: string
  targets: RuleTargetRequest[]
  description?: string | null
  isEnabled?: boolean
  priority?: number
  condition?: string | null
  chain?: boolean
  fallbacks?: string[] | null
}

export interface ConfigTarget {
  modelName: string
  priority: number
  weight: number
}

/** What the gateway does when the content guard flags a request or answer (per key). */
export const CONTENT_GUARD_POLICY_VALUES = ['Off', 'Record', 'Block'] as const
export type ContentGuardPolicy = (typeof CONTENT_GUARD_POLICY_VALUES)[number]

/** Where integrations reach the Data API (null when not configured) and the permissions a key can hold. */
export interface DataAccessDto {
  /** The Data API's public address; null when the admin API has no DataApi:PublicUrl. */
  dataApiUrl: string | null
  permissions: string[]
}

/** A new Data API key with its secret, which is shown this once and never stored. */
export interface DataApiKeyCreatedDto {
  key: DataApiKeyDto
  /** Shown once, never retrievable again. */
  secret: string
}

export interface DataApiKeyDto {
  id: string
  name: string
  description: string | null
  prefix: string
  permissions: string[]
  status: KeyStatus
  createdAt: IsoDateTime
  createdBy: string | null
  expiresAt: IsoDateTime | null
  revokedAt: IsoDateTime | null
  /** Approximate: the Data API records use at most every five minutes. */
  lastUsedAt: IsoDateTime | null
  version: number
}

export interface DataApiKeyRequest {
  name: string
  permissions: string[]
  description?: string | null
  expiresAt?: IsoDateTime | null
  /** The version that was changed, as the last answer gave it. If it is another one by now, nothing is saved: 409 with code changed_meanwhile. Omitted = saved whatever was changed meanwhile. A new item needs none. */
  version?: number | null
}

/** Where a provider processes data. Drives PII routing and key residency restrictions. */
export const DATA_RESIDENCY_VALUES = ['OnPrem', 'Eu', 'External'] as const
export type DataResidency = (typeof DATA_RESIDENCY_VALUES)[number]

export interface DepartmentDto {
  id: string
  name: string
  costCenterCode: string
  isActive: boolean
  teamCount: number
  createdAt: IsoDateTime
  /** Values of the identity provider's group claim whose members get this department's scope at sign-in. */
  memberGroups: string[]
  version: number
}

export interface DepartmentEmailDto {
  enabled: boolean
  addresses: string[]
  /** Whether a gateway admin has turned email notifications on. Until then nothing is sent, whatever is set here. */
  serverReady: boolean
  updatedAt: IsoDateTime | null
  lastSentAt: IsoDateTime | null
  lastFailure: EmailFailure | null
  lastFailureAt: IsoDateTime | null
  version: number
}

export interface DepartmentEmailRequest {
  /** Whether the department is emailed about its own keys and budgets. */
  enabled: boolean
  /** Kept while it is off. At least one to turn it on. */
  addresses: string[]
  /** The version that was changed, as the last answer gave it. If it is another one by now, nothing is saved: 409 with code changed_meanwhile. Omitted = saved whatever was changed meanwhile. A new item needs none. */
  version?: number | null
}

export interface DepartmentRequest {
  name: string
  costCenterCode: string
  isActive?: boolean
  /** Values of the identity provider's group claim whose members get this department's scope. Omitted = unchanged; [] clears it. */
  memberGroups?: string[] | null
  /** The version that was changed, as the last answer gave it. If it is another one by now, nothing is saved: 409 with code changed_meanwhile. Omitted = saved whatever was changed meanwhile. A new item needs none. */
  version?: number | null
}

export interface DiscoveredModel {
  id: string
  displayName: string
  kind: ModelKind
  parameterProfile: ParameterProfile
  contextWindow: number | null
  features: string[]
  price: PriceRates | null
  alreadyAdded: boolean
  /** Where a suggested price came from, e.g. the Azure list price meters of a Foundry deployment. */
  priceSource: string | null
  /** From models.dev when the provider has a list. */
  description: string | null
  /** The model behind an Azure deployment. */
  baseModel: string | null
  /** The publisher of a Foundry deployment's model (Cohere). */
  publisher: string | null
  residency: DataResidency | null
  /** What the provider expects when it differs from Id (GDM bills quality=advanced as docling-advanced, but the request still goes to docling with the quality field). Null means Id. */
  upstreamModel: string | null
  /** The day the provider retires the model, when it publishes one (docs/model-availability.md, Retirement dates). */
  retiresOn: string | null
}

/** `POST /api/providers/{id}/discover-models`: the models the provider offers, and those it no longer lists. */
export interface DiscoveryResultDto {
  models: DiscoveredModel[]
  unlisted: UnlistedModelDto[]
}

export interface DrainRequest {
  drained: boolean
}

export const EMAIL_FAILURE_VALUES = ['ConnectionFailed', 'TimedOut', 'TlsFailed', 'SignInRefused', 'SenderRefused', 'RecipientsRefused', 'MessageRefused', 'PasswordUnreadable'] as const
export type EmailFailure = (typeof EMAIL_FAILURE_VALUES)[number]

/** Who is told about what. */
export interface EmailRecipientsDto {
  /** null for a new list. A list keeps its id, so it is not told again about what it knows. */
  id?: string | null
  /** For the administrators, and at the end of each email. */
  name: string
  addresses: string[]
  topics: NotificationTopic[]
}

/** How the connection to the mail server is protected. */
export const EMAIL_SECURITY_VALUES = ['StartTls', 'Tls', 'None'] as const
export type EmailSecurity = (typeof EMAIL_SECURITY_VALUES)[number]

export interface EmailSettingsDto {
  enabled: boolean
  /** Empty until it is set. */
  host: string
  port: number
  security: EmailSecurity
  userName: string | null
  /** Whether a password is stored; the password itself is never returned. */
  passwordSet: boolean
  fromAddress: string
  consoleUrl: string | null
  recipients: EmailRecipientsDto[]
  updatedAt: IsoDateTime | null
  lastSentAt: IsoDateTime | null
  lastFailure: EmailFailure | null
  lastFailureAt: IsoDateTime | null
  version: number
}

export interface EmailSettingsRequest {
  enabled: boolean
  recipients: EmailRecipientsDto[]
  /** The version that was changed, as the last answer gave it. If it is another one by now, nothing is saved: 409 with code changed_meanwhile. Omitted = saved whatever was changed meanwhile. A new item needs none. */
  version?: number | null
  host: string
  port: number
  security: EmailSecurity
  /** Empty: the server takes mail without signing in. */
  userName?: string | null
  /** null keeps the stored one, which is only sent to the server it was saved for; empty removes it. */
  password?: string | null
  fromAddress: string
  /** This console's address, for the link in emails; empty leaves it out. */
  consoleUrl?: string | null
}

export interface EmailTestDto {
  /** The mail server took the message. It can still be stopped on the way. */
  sent: boolean
  failure: EmailFailure | null
  /** The mail server's SMTP status code, when it refused with one. */
  statusCode: number | null
}

/** Sends a test with these values, saved or not. */
export interface EmailTestRequest {
  to: string
  host: string
  port: number
  security: EmailSecurity
  /** Empty: the server takes mail without signing in. */
  userName?: string | null
  /** null keeps the stored one, which is only sent to the server it was saved for; empty removes it. */
  password?: string | null
  fromAddress: string
  /** This console's address, for the link in emails; empty leaves it out. */
  consoleUrl?: string | null
}

export interface FirstTokenStatsDto {
  avg: number | null
  p50: number | null
  p95: number | null
}

export const GATEWAY_ENDPOINT_VALUES = ['ChatCompletions', 'Embeddings', 'Responses', 'AnthropicMessages', 'Models', 'AudioTranscriptions', 'AudioTranslations', 'Realtime', 'RealtimeTranslations', 'ImageGenerations', 'ImageEdits', 'AnthropicCountTokens', 'Rerank', 'Context', 'AudioSpeech', 'DocumentConversion', 'SystemOne', 'Forecast', 'RealtimeGdm'] as const
export type GatewayEndpoint = (typeof GATEWAY_ENDPOINT_VALUES)[number]

/** A page or an image of the handbook. */
export interface HandbookFile {
  /** Its path in the handbook, as GET /api/handbook/files/{path} takes it. */
  path: string
  /** Its path in Fors's repository, which the links between pages are relative to. */
  source: string
  /** A page's title; null for an image. */
  title: string | null
  /** Other words a page is found by, Swedish ones included. */
  also: string[]
  /** The SHA-256 of the content in lower-case hexadecimal, so a copy can be kept up to date. */
  sha256: string
}

/** The handbook's files and the version they belong to. No files: this installation has no handbook. */
export interface HandbookIndex {
  version: string
  files: HandbookFile[]
}

/** A section of the handbook that matches a search. */
export interface HandbookSearchHit {
  /** The page's path in the handbook. */
  path: string
  /** The page's title. */
  title: string
  /** The section's heading; the title for the page's beginning. */
  section: string
  /** The section's heading as it is named in the page's address; null for the page's beginning. */
  anchor: string | null
  /** The text around the first match, without marks. */
  excerpt: string
}

export interface HandbookSearchRequest {
  /** The words to look for. */
  q: string
}

export interface HttpValidationProblemDetails {
  type: string | null
  title: string | null
  status: number | null
  detail: string | null
  instance: string | null
  errors: Record<string, string[]>
}

export interface IgnoredRuleView {
  ruleId: string
  ruleName: string
  message: string
  position: number | null
  length: number | null
}

/** What uses a model, or all models of a provider: the routes, the routing rules, the keys that name them (at most int ImpactService.MaxKeys, those left without a model first; `KeyCount` counts all) and the requests of the last 7 days. */
export interface ImpactDto {
  routes: ImpactUse[]
  routingRules: ImpactUse[]
  /** At most 50, those left without a model first; keyCount counts all. */
  keys: ImpactKey[]
  keyCount: number
  requests7d: number
}

/** A key limited to models or providers that allows one of the models. `OnlyThese`: it allows nothing else that exists. */
export interface ImpactKey {
  id: string
  name: string
  team: string
  /** The key allows nothing else that exists. */
  onlyThese: boolean
}

/** A route or routing rule that uses the models. `Works`: it has a working target now; `Stops`: it has none without the models; `Direct`: it names one of them itself, so the model cannot be deleted before it is changed (a rule that is not direct reaches the model through a route). */
export interface ImpactUse {
  id: string
  name: string
  isEnabled: boolean
  /** It has a working target now. */
  works: boolean
  /** It has none without the model. */
  stops: boolean
  /** It names the model itself, so the model cannot be deleted before it is changed; false: a rule that reaches it through a route. */
  direct: boolean
}

export interface ImportedKeyDto {
  name: string
  /** Null in a preview of a key that would be created. */
  id: string | null
  prefix: string | null
  state: ProvisionedKeyState
  /** Only in the answer to the import that created the key; never again. */
  secret: string | null
}

/** A route or routing rule that stands in the way of a change. */
export interface InUseItem {
  id: string
  name: string
}

/** A budget that applies to a key: its own (and its rotation predecessors'), its team's and its department's. `spent` is in the budget's unit (USD, or tokens for a token quota) in the current period. */
export interface IntegrationBudgetDto {
  id: string
  scope: BudgetScope
  scopeId: string
  unit: BudgetUnit
  limit: number
  residency: DataResidency | null
  period: BudgetPeriod
  periodStart: IsoDateTime
  periodEnd: IsoDateTime
  spent: number
  percentUsed: number
  exhausted: boolean
}

export interface IntegrationBudgetsDto {
  keyId: string
  items: IntegrationBudgetDto[]
}

/** An integration with its owner team and how many keys (not revoked) it has of each kind. Every key manager can list integrations, to mark a key as assigned to one; only gateway admins change them. */
export interface IntegrationDto {
  id: string
  name: string
  description: string | null
  ownerTeamId: string
  ownerTeamName: string | null
  ownerDepartmentId: string | null
  ownerDepartmentName: string | null
  isActive: boolean
  createdAt: IsoDateTime
  createdBy: string | null
  /** Keys that are not revoked, of each kind. */
  credentialKeys: number
  assignedKeys: number
  version: number
}

/** What an import created or would create. Guid? IntegrationImportDto.IntegrationId is null in a preview that would create the integration; a key's secret is set only in the answer to the import that created it. bool IntegrationImportDto.DefaultOwner: the manifest names no owner and the integration is created with the default owner made from its name (a warning says which team). */
export interface IntegrationImportDto {
  integrationId: string | null
  integrationName: string
  createdIntegration: boolean
  createdTeam: boolean
  createdDepartment: boolean
  /** The manifest names no owner, so the new integration gets a team (and department) made from its name; a warning says which. */
  defaultOwner: boolean
  keys: ImportedKeyDto[]
  /** Existing settings that differ from the manifest, which were not changed, and where a default owner placed the integration. */
  warnings: string[]
}

/** A manifest (docs/integrations.md, <i>Provisioning from a manifest</i>) to preview or import. */
export interface IntegrationImportRequest {
  manifest: string
}

/** What a key can be in an integration, for the key form. */
export interface IntegrationOptionsDto {
  scopes: string[]
  roles: IntegrationRole[]
}

/** A manifest the admin console offers as a starting point; string IntegrationPresetDto.Manifest is the file as written. */
export interface IntegrationPresetDto {
  id: string
  title: string
  description: string | null
  /** The file as written, to edit before previewing. */
  manifest: string
}

export interface IntegrationRequest {
  name: string
  ownerTeamId: string
  description?: string | null
  isActive?: boolean
  /** The version that was changed, as the last answer gave it. If it is another one by now, nothing is saved: 409 with code changed_meanwhile. Omitted = saved whatever was changed meanwhile. A new item needs none. */
  version?: number | null
}

/** A key's part in an Integration (docs/integrations.md). */
export const INTEGRATION_ROLE_VALUES = ['None', 'Credential', 'Assigned'] as const
export type IntegrationRole = (typeof INTEGRATION_ROLE_VALUES)[number]

export interface IntegrationUsageDto {
  from: string
  to: string
  granularity: string
  groupBy: string[]
  items: IntegrationUsageRow[]
}

/** One row of usage: the period (Europe/Stockholm date it starts), and the key, model and step when the request groups by them (null otherwise, and step null for usage summarised by month before the retention boundary). */
export interface IntegrationUsageRow {
  period: string
  keyId: string | null
  keyName: string | null
  model: string | null
  step: string | null
  requests: number
  successfulRequests: number
  inputTokens: number
  cachedInputTokens: number
  outputTokens: number
  costUsd: number
}

/** A new key with its secret, which is shown this once; null for a key assigned to an integration, which has none. */
export interface KeyCreatedDto {
  key: KeyDto
  /** Shown once, never retrievable again; null for a key assigned to an integration, which has no secret. */
  secret: string | null
}

export interface KeyDto {
  id: string
  teamId: string
  teamName: string | null
  departmentId: string | null
  departmentName: string | null
  name: string
  description: string | null
  prefix: string
  status: KeyStatus
  isEnabled: boolean
  createdAt: IsoDateTime
  /** The creator's id at the sign-in provider. */
  createdBy: string | null
  /** The creator's name or e-mail when the key was made; null when it was not known. */
  createdByName: string | null
  expiresAt: IsoDateTime | null
  revokedAt: IsoDateTime | null
  graceUntil: IsoDateTime | null
  lastUsedAt: IsoDateTime | null
  /** Empty = all models allowed. */
  allowedModels: string[]
  /** Empty = all residencies allowed. */
  allowedResidencies: DataResidency[]
  /** Provider account names the key may use. Empty = all providers. */
  allowedProviders: string[]
  piiPolicy: PiiPolicy
  /** Which file parts (images, documents, audio, video) requests may carry. */
  attachmentPolicy: AttachmentPolicy
  requestsPerMinute: number | null
  tokensPerMinute: number | null
  rotatedToKeyId: string | null
  /** True when the full key is stored encrypted and a gateway-admin can reveal it. */
  canReveal: boolean
  /** Client addresses (single IPs or CIDR networks) the key may be used from. Empty = any address. */
  allowedIpRanges: string[]
  /** Tools the provider runs itself (web search, MCP, ...). False: only function tools. */
  allowProviderTools: boolean
  /** Conversations kept at the provider (store, background, conversations). False: refused, Responses get store: false. */
  allowProviderStorage: boolean
  /** Requests in flight at once across all gateway instances; null = no limit. */
  maxConcurrentRequests: number | null
  requestPolicy: RequestPolicy | null
  /** What the on-prem content guard does with the key's requests (docs/content-guard.md). */
  contentGuardPolicy: ContentGuardPolicy
  /** Every request must send x-fors-max-residency (400 otherwise). */
  requireMaxResidency: boolean
  /** The integration the key belongs to (docs/integrations.md); null for an ordinary key. */
  integrationId: string | null
  integrationName: string | null
  /** Assigned keys are used only through the integration; credential keys are the integration's own. */
  integrationRole: IntegrationRole
  /** What a credential key may do on the Integration API. */
  integrationScopes: string[] | null
  version: number
}

export interface KeyRequest {
  teamId: string
  name: string
  allowedModels: string[]
  allowedResidencies: DataResidency[]
  piiPolicy: PiiPolicy
  description?: string | null
  expiresAt?: IsoDateTime | null
  requestsPerMinute?: number | null
  tokensPerMinute?: number | null
  isEnabled?: boolean
  /** Provider account names the key may use. Empty = all; omitted = unchanged. */
  allowedProviders?: string[] | null
  attachmentPolicy?: AttachmentPolicy | null
  /** Single IPs or CIDR networks. Empty = any address; omitted = unchanged. */
  allowedIpRanges?: string[] | null
  /** Omitted = false on create, unchanged on update. */
  allowProviderTools?: boolean | null
  allowProviderStorage?: boolean | null
  maxConcurrentRequests?: number | null
  requestPolicy?: RequestPolicy | null
  contentGuardPolicy?: ContentGuardPolicy | null
  /** Requests must send x-fors-max-residency. Omitted = off on create, unchanged on update. */
  requireMaxResidency?: boolean | null
  /** The integration the key belongs to (docs/integrations.md); set on create only, an update must leave it out or repeat it. */
  integrationId?: string | null
  integrationRole?: IntegrationRole | null
  /** What a credential key may do on the Integration API; gateway admins only. Omitted = none on create, unchanged on update. */
  integrationScopes?: string[] | null
  /** The version that was changed, as the last answer gave it. If it is another one by now, nothing is saved: 409 with code changed_meanwhile. Omitted = saved whatever was changed meanwhile. A new item needs none. */
  version?: number | null
}

export interface KeyRotatedDto {
  key: KeyDto
  secret: string
  previousKey: KeyDto
}

export const KEY_ROTATION_MODE_VALUES = ['RevokeImmediately', 'Grace24Hours', 'Grace7Days'] as const
export type KeyRotationMode = (typeof KEY_ROTATION_MODE_VALUES)[number]

export interface KeySecretDto {
  secret: string
}

export const KEY_STATUS_VALUES = ['Active', 'InGracePeriod', 'Expired', 'Revoked', 'Disabled'] as const
export type KeyStatus = (typeof KEY_STATUS_VALUES)[number]

/** Average and percentiles in milliseconds; null when no request in the bucket had the timing. */
export interface LatencyStatsDto {
  avg: number | null
  p50: number | null
  p90: number | null
  p95: number | null
  p99: number | null
}

/** The newest published release (drafts and pre-releases excluded). */
export interface LatestReleaseDto {
  version: string
  name: string
  /** The release page on github.com. */
  url: string
  publishedAt: IsoDateTime | null
}

/** A new logo, base64-encoded: PNG, JPEG, WebP or SVG, at most int Branding.MaxLogoBytes bytes. The type is detected from the content, not taken from the client. */
export interface LogoRequest {
  data: string
}

/** `BeforeFirstPrice`: how many of the requests came before the model had any price, and get its first one. */
export interface MissingCostModelDto {
  modelId: string
  model: string
  providerName: string
  requests: number
  /** Of these, how many came before the model had any price (they get its first one). */
  beforeFirstPrice: number
  costUsd: number
}

/** Free requests per model that would have cost something, from `From` (never before the oldest kept usage record) to `To`. */
export interface MissingCostsDto {
  from: IsoDateTime
  to: IsoDateTime
  models: MissingCostModelDto[]
}

/** `More`: the call stopped at its limit; the same call again goes on. */
export interface MissingCostsFilledDto {
  requests: number
  costUsd: number
  /** The call stopped at its limit: the same call again goes on. */
  more: boolean
}

export interface MissingCostsRequest {
  from?: IsoDateTime | null
  to?: IsoDateTime | null
  modelIds?: string[] | null
}

/** The daily availability check. `LastRunAt`, `Checked`, `Failed`, `NewlyUnlisted`, `Disabled` and `Error` describe this admin API instance's last run; `Providers` come from the database. */
export interface ModelAvailabilityStatusDto {
  /** Admin:CheckModelAvailability. */
  enabled: boolean
  lastRunAt: IsoDateTime | null
  /** Providers whose list was read completely at the last run. */
  checked: number
  failed: number
  newlyUnlisted: number
  disabled: number
  error: string | null
  nextRunAt: IsoDateTime | null
  running: boolean
  providers: ProviderModelCheckDto[]
  /** Another admin API instance did the last run, so this one has no figures of it. */
  ranElsewhere: boolean
}

export interface ModelDto {
  id: string
  providerId: string
  providerName: string | null
  residency: DataResidency | null
  name: string
  upstreamModel: string
  kind: ModelKind
  parameterProfile: ParameterProfile
  contextWindow: number | null
  isEnabled: boolean
  features: string[]
  currentPrice: PriceDto | null
  /** What clients call the model: its name, or provider/name when another provider has a model of the same name. */
  publicName: string
  /** What the model is good for, shown in the catalogue; filled from models.dev when empty. */
  description: string | null
  /** The price follows the models.dev list price when the model is listed and its provider allows it. */
  autoUpdatePrice: boolean
  /** List: follows the models.dev price (no prices by hand). Unlisted: not in models.dev, priced by hand until it is. Manual: automatic prices are off for the model, its provider or the gateway. */
  priceMode: PriceMode
  /** The model's models.dev entry (provider/model); null when it has none. */
  priceListKey: string | null
  /** The model behind an Azure deployment (gpt-4.1 behind prod-chat) or an Amazon Bedrock ARN; null when upstreamModel is the model. */
  baseModel: string | null
  residencyOverride: DataResidency | null
  /** The publisher of the model behind a Foundry deployment (Cohere), from discovery. */
  publisher: string | null
  /** A Foundry reranker's request base URL as set; null = derived from the publisher. */
  requestBaseUrl: string | null
  requestAuthMode: ProviderAuthMode | null
  /** Where a Foundry reranker is called (the gateway appends /rerank); null when it has no address or is not one. */
  rerankBaseUrl: string | null
  /** The most output tokens one answer can have; null = not known. At most the context window. */
  maxOutputTokens: number | null
  /** Since when the provider no longer lists the model; null while it does (docs/model-availability.md). */
  unlistedSince: IsoDateTime | null
  /** An admin keeps the unlisted model as it is. */
  unlistedAcknowledged: boolean
  /** The retirement date in effect, yyyy-mm-dd: the admin's, else the provider's; null without one. */
  retiresOn: string | null
  /** The retirement date an admin set; null = the provider's applies. */
  retiresOnOverride: string | null
  /** The retirement date the provider publishes. */
  providerRetiresOn: string | null
  version: number
}

export interface ModelEnabledRequest {
  enabled: boolean
}

export interface ModelInfoView {
  name: string
  exists: boolean
  type: string
  kind: string | null
  enabled: boolean
}

export const MODEL_KIND_VALUES = ['Chat', 'Embedding', 'Transcription', 'Realtime', 'SpeechTranslation', 'Image', 'Rerank', 'SpeechSynthesis', 'DocumentConversion', 'Decision', 'Forecast'] as const
export type ModelKind = (typeof MODEL_KIND_VALUES)[number]

/** The daily models.dev update. `Enabled`: `Admin:AutoUpdatePrices` is on and a list is set. `LastRunAt`, `Followed`, `Updated`, `Enriched` and `Error` describe this admin API instance's last run (null before the first). */
export interface ModelListSyncDto {
  /** Admin:AutoUpdatePrices is on and a price list is set (Admin:PriceListUrl). */
  enabled: boolean
  priceListUrl: string | null
  lastRunAt: IsoDateTime | null
  /** Unlocked models found in the price list at the last run. */
  followed: number
  /** Prices added at the last run. */
  updated: number
  /** Models whose empty description, capabilities or context window were filled at the last run. */
  enriched: number
  error: string | null
  nextRunAt: IsoDateTime | null
  running: boolean
  /** GDM's public catalogue, when configured; prices need gdmSekPerUsd. */
  gdmCatalogUrl: string | null
  gdmCatalogLoadedAt: IsoDateTime | null
  gdmCatalogError: string | null
  gdmSekPerUsd: number | null
  /** Riksbanken's SEK/USD rate for GDM providers that use it; null when Admin:RiksbankRateUrl is empty. */
  riksbankRateUrl: string | null
  riksbankSekPerUsd: number | null
  /** The banking day of the rate, yyyy-mm-dd. */
  riksbankRateDate: string | null
  riksbankRateError: string | null
  /** Another admin API instance did the last run, so this one has no figures of it. */
  ranElsewhere: boolean
}

export interface ModelRequest {
  providerId: string
  name: string
  upstreamModel: string
  kind: ModelKind
  parameterProfile: ParameterProfile
  contextWindow?: number | null
  isEnabled?: boolean
  price?: PriceRequest | null
  features?: string[] | null
  /** The price follows the models.dev list price when the model is listed. Omitted = unchanged (a new model: on). */
  autoUpdatePrice?: boolean | null
  /** Omitted = unchanged; empty removes it. */
  description?: string | null
  /** The model behind an Azure deployment (gpt-4.1 behind prod-chat) or an Amazon Bedrock ARN (anthropic.claude-opus-5-5). Omitted = unchanged; empty removes it. */
  baseModel?: string | null
  residency?: DataResidency | null
  /** The publisher of the model behind a Foundry deployment (Cohere), set by discovery. Omitted = unchanged; empty removes it. */
  publisher?: string | null
  /** A Foundry rerank deployment's request base URL, when the one derived from the publisher is wrong. Omitted = unchanged; empty removes it (the derived one is used). */
  requestBaseUrl?: string | null
  requestAuthMode?: ProviderAuthMode | null
  /** The most output tokens one answer can have, handed out on /v1/models. Null or omitted = not known (like ContextWindow, a PUT replaces it); at most the context window. */
  maxOutputTokens?: number | null
  /** The retirement date an admin sets (yyyy-MM-dd), which wins over the provider's. Omitted = unchanged; empty removes it. */
  retiresOn?: string | null
  /** For a new model only: the retirement date discovery found, which the daily check then keeps up to date. */
  providerRetiresOn?: string | null
  /** The admin knows that another provider has a model of this name, so clients must name the provider from now on (ModelReferenceService.ShareNameAsync). Without it such a name is answered 409 with code model_name_shared. */
  confirmSharedName?: boolean
  /** The version that was changed, as the last answer gave it. If it is another one by now, nothing is saved: 409 with code changed_meanwhile. Omitted = saved whatever was changed meanwhile. A new item needs none. */
  version?: number | null
}

export interface NetworkSettingsDto {
  /** Reverse proxies whose X-Forwarded-For the gateway believes. Empty = the header is ignored. */
  trustedProxies: string[]
  updatedAt: IsoDateTime | null
  observed: ObservedConnectionDto
  version: number
}

export interface NetworkSettingsRequest {
  trustedProxies: string[]
  /** The version that was changed, as the last answer gave it. If it is another one by now, nothing is saved: 409 with code changed_meanwhile. Omitted = saved whatever was changed meanwhile. A new item needs none. */
  version?: number | null
}

/** What a list of recipients can be told about: groups of what <i>Needs attention</i> shows. Stored by name. */
export const NOTIFICATION_TOPIC_VALUES = ['Providers', 'Budgets', 'Routing', 'Models', 'Keys', 'Prices'] as const
export type NotificationTopic = (typeof NOTIFICATION_TOPIC_VALUES)[number]

/** The connection the admin API saw for this request, to help find the proxy's address: behind the same proxy as the gateway, RemoteAddress is the proxy and ForwardedFor what it added. */
export interface ObservedConnectionDto {
  remoteAddress: string | null
  forwardedFor: string | null
}

export interface OpsHealthDto {
  checkedAt: IsoDateTime
  components: ComponentHealthDto[]
  versions: VersionsDto
  usageWriter: UsageWriterStatus | null
  providers: ProviderHealthDto[]
}

export interface PageDtoOfAuditEntryDto {
  items: AuditEntryDto[]
  total: number
}

export interface PageDtoOfUsageRequestDto {
  items: UsageRequestDto[]
  total: number
}

/** How request parameters must be adapted for a model family. Data-driven so new families (e.g. GPT-6) are configuration, not code. */
export const PARAMETER_PROFILE_VALUES = ['Standard', 'OpenAIReasoning'] as const
export type ParameterProfile = (typeof PARAMETER_PROFILE_VALUES)[number]

export interface PiiActionCountDto {
  action: PiiPolicy
  requests: number
}

export const PII_CATEGORY_VALUES = ['Personnummer', 'Samordningsnummer', 'Email', 'Phone', 'Iban'] as const
export type PiiCategory = (typeof PII_CATEGORY_VALUES)[number]

/** Requests (and values found) per category; a request with several categories counts once in each. */
export interface PiiCategoryCountDto {
  /** A built-in kind (PiiCategory) or a filter's name. */
  category: string
  requests: number
  occurrences: number
}

/** A kind of personal data the administrators define. */
export interface PiiFilterDto {
  /** Shown in PII incidents and in the client's error: letters, digits, spaces, hyphens, underscores. */
  name: string
  /** A regular expression, matched without regard to case. No lookarounds or back references. */
  pattern: string
  /** What a match is replaced with when a key's policy is Redact, without the brackets. */
  placeholder: string
  mode: PiiFilterMode
}

export const PII_FILTER_MODE_VALUES = ['Detect', 'RecordOnly'] as const
export type PiiFilterMode = (typeof PII_FILTER_MODE_VALUES)[number]

/** How many values of one category a request contained. */
export interface PiiFindingDto {
  /** A built-in kind (PiiCategory) or the name of an administrator's filter, which may be gone by now. */
  category: string
  count: number
}

/** What helps an administrator tell a real value from a false positive, without the value: facts from this list only. They are stored as one number (PiiHints? UsageRecord.PiiHints), so nothing of the text can end up there. A request with several values has the facts of all of them. The numbers are stored: never reuse or change one. */
export const PII_HINTS_VALUES = ['None', 'CheckDigitRight', 'CheckDigitWrong', 'Labelled', 'MaybeTimestamp', 'NoSuchDate', 'MobileNumber', 'LandlineNumber', 'PhoneDigitsOnly', 'SharedMailbox', 'TestOrInternalAddress', 'InToolData', 'CheckTimedOut'] as const
export type PiiHints = (typeof PII_HINTS_VALUES)[number]

/** A request in which PII was detected (any policy except `Off`: `Allow` counts as "detected and forwarded"). */
export interface PiiIncidentDto {
  requestId: string
  timestamp: IsoDateTime
  keyId: string
  keyPrefix: string
  keyName: string
  teamId: string
  teamName: string
  departmentId: string
  departmentName: string
  endpoint: string
  requestedModel: string
  providerName: string | null
  action: PiiPolicy
  categories: PiiFindingDto[]
  outcome: RequestOutcome
  statusCode: number
  routingRuleName: string | null
  /** Facts that help tell a false positive, never the values; empty on requests from before they were stored. */
  hints: PiiHints[]
}

/** One page of incidents matching every filter, plus the breakdown per category and action for the period and owner filters only (so the tiles still show every category while one is selected). */
export interface PiiIncidentReportDto {
  from: IsoDateTime
  to: IsoDateTime
  items: PiiIncidentDto[]
  total: number
  totalIncidents: number
  categories: PiiCategoryCountDto[]
  actions: PiiActionCountDto[]
}

export const PII_POLICY_VALUES = ['Off', 'Allow', 'Redact', 'Block', 'RerouteToOnPrem'] as const
export type PiiPolicy = (typeof PII_POLICY_VALUES)[number]

export interface PiiSettingsDto {
  /** What is always looked for in requests of keys with a PII policy. */
  builtIn: PiiCategory[]
  filters: PiiFilterDto[]
  /** Email addresses, *@domain and phone numbers that are not flagged. */
  exceptions: string[]
  updatedAt: IsoDateTime | null
  version: number
}

export interface PiiSettingsRequest {
  /** The version that was changed, as the last answer gave it. If it is another one by now, nothing is saved: 409 with code changed_meanwhile. Omitted = saved whatever was changed meanwhile. A new item needs none. */
  version?: number | null
  filters: PiiFilterDto[]
  exceptions: string[]
}

export interface PiiTestDto {
  matches: PiiTestMatchDto[]
  /** The text as a key with the policy Redact would send it on. */
  redacted: string
}

export interface PiiTestMatchDto {
  /** A built-in kind (PiiCategory) or a filter's name. */
  category: string
  value: string
  /** Found by a filter that only records. */
  recordOnly: boolean
}

/** A text to try filters on, saved or not. It is neither stored nor logged. */
export interface PiiTestRequest {
  text: string
  filters: PiiFilterDto[]
  exceptions: string[]
}

/** The price; `source` is where it came from (e.g. `models.dev anthropic/claude-opus-4-5`), null when an admin entered it. */
export interface PriceDto {
  effectiveFrom: IsoDateTime
  source: string | null
  inputPerMillionUsd: number
  cachedInputPerMillionUsd: number
  outputPerMillionUsd: number
  /** Audio tokens of realtime and gpt-4o-transcribe models; 0 bills them as text tokens. */
  audioInputPerMillionUsd: number
  audioOutputPerMillionUsd: number
  /** Image models billed per picture (DALL·E, FLUX). Token-billed image models (gpt-image-1) use the token prices. */
  perImageUsd: number
  /** Prompt-cache writes (Anthropic); null bills them at the input price. */
  cacheWriteInputPerMillionUsd: number | null
  /** Speech-to-text models billed by duration (Whisper). */
  audioPerMinuteUsd: number
  /** Document models billed per converted page (GDM docling). */
  perPageUsd: number
  /** Image models billed per generated megapixel (GDM FLUX). */
  perMegapixelUsd: number
}

/** Whose price a model has: the list's (`List`), an admin's because the list does not have the model (`Unlisted`), or an admin's by choice or because the provider's prices do not follow the list (`Manual`; Azure deployments, whose price depends on region and deployment type, get the list price only when they have none). */
export const PRICE_MODE_VALUES = ['List', 'Unlisted', 'Manual'] as const
export type PriceMode = (typeof PRICE_MODE_VALUES)[number]

/** What a model costs, in USD: the rates of a ModelPrice without its date and source. Every copy and comparison of a price goes through this record, so a new way of pricing is added here and in ModelPrice (what each rate means is described there), not in every place that handles prices. */
export interface PriceRates {
  inputPerMillionUsd: number
  cachedInputPerMillionUsd: number
  outputPerMillionUsd: number
  /** Audio tokens of realtime and gpt-4o-transcribe models; 0 bills them as text tokens. */
  audioInputPerMillionUsd: number
  audioOutputPerMillionUsd: number
  /** Image models billed per picture (DALL·E, FLUX). Token-billed image models (gpt-image-1) use the token prices. */
  perImageUsd: number
  /** Prompt-cache writes (Anthropic); null bills them at the input price. */
  cacheWriteInputPerMillionUsd: number | null
  /** Speech-to-text models billed by duration (Whisper). */
  audioPerMinuteUsd: number
  /** Document models billed per converted page (GDM docling). */
  perPageUsd: number
  /** Image models billed per generated megapixel (GDM FLUX). */
  perMegapixelUsd: number
}

export interface PriceRequest {
  inputPerMillionUsd: number
  cachedInputPerMillionUsd: number
  outputPerMillionUsd: number
  /** Optional, defaults to now. */
  effectiveFrom?: IsoDateTime | null
  /** Speech-to-text models billed by duration (Whisper). Omitted = 0. */
  audioPerMinuteUsd?: number
  /** Audio tokens of realtime and gpt-4o-transcribe models. Omitted = 0 (billed as text tokens). */
  audioInputPerMillionUsd?: number
  audioOutputPerMillionUsd?: number
  /** Image models billed per picture (DALL·E, FLUX). Omitted = 0 (token-billed models such as gpt-image-1 use the token prices). */
  perImageUsd?: number
  /** Prompt-cache writes (Anthropic: 1.25x input). Omitted = null (billed at the input price). */
  cacheWriteInputPerMillionUsd?: number | null
  /** Document models billed per converted page (GDM docling). Omitted = 0. */
  perPageUsd?: number
  /** Image models billed per megapixel (GDM FLUX). Omitted = 0. */
  perMegapixelUsd?: number
}

export interface ProblemDetails {
  type: string | null
  title: string | null
  status: number | null
  detail: string | null
  instance: string | null
}

export const PROVIDER_AUTH_MODE_VALUES = ['None', 'Bearer', 'ApiKeyHeader', 'XApiKeyHeader', 'AwsAccessKey', 'GoogleServiceAccount'] as const
export type ProviderAuthMode = (typeof PROVIDER_AUTH_MODE_VALUES)[number]

/** One provider in one bucket that had traffic (buckets without traffic are left out). */
export interface ProviderBucketDto {
  providerId: string
  start: IsoDateTime
  requests: number
  providerErrors: number
  errorRate: number
  fallbacks: number
  p50FirstTokenMs: number | null
  p95FirstTokenMs: number | null
}

export const PROVIDER_CAPABILITIES_VALUES = ['ChatCompletions', 'Embeddings', 'Responses', 'AnthropicMessages', 'Streaming', 'AudioTranscriptions', 'Realtime', 'Images', 'Rerank', 'AudioTranslations', 'AudioSpeech', 'DocumentConversion', 'Decision', 'Forecast', 'VllmRealtime'] as const
export type ProviderCapabilities = (typeof PROVIDER_CAPABILITIES_VALUES)[number]

/** How many attempts at a provider failed with one cause. */
export interface ProviderCauseDto {
  cause: ProviderFailureCause
  count: number
}

export interface ProviderDto {
  id: string
  name: string
  displayName: string | null
  type: ProviderType
  baseUrl: string
  authMode: ProviderAuthMode
  hasCredential: boolean
  residency: DataResidency
  capabilities: ProviderCapabilities[]
  isEnabled: boolean
  isDrained: boolean
  timeoutSeconds: number
  createdAt: IsoDateTime
  deploymentCount: number
  /** The provider's models follow the models.dev list price (each model can opt out). */
  autoUpdatePrices: boolean
  /** The models.dev provider its models are looked up in; null when it has none (every price is set by hand). */
  priceList: string | null
  /** GDM only: SEK list prices are converted at Riksbanken's latest SEK/USD rate instead of Admin:GdmSekPerUsd. */
  riksbankExchangeRate: boolean
  /** The daily check disables models the provider no longer lists when their routes keep a working target (docs/model-availability.md). */
  disableUnlistedModels: boolean
  /** When the provider's model list was last read completely; null before the first check. */
  modelsCheckedAt: IsoDateTime | null
  /** Why the last attempt to read the model list failed; null after a complete listing. */
  modelsCheckError: string | null
  /** Models the provider no longer lists, acknowledged ones not counted. */
  unlistedCount: number
  version: number
}

/** Why an attempt at a provider failed. Decides fallback, circuit and pause in the gateway, and is the only thing kept of the failure (with its status): never the provider's error text, which may quote the request. Stored by name. */
export const PROVIDER_FAILURE_CAUSE_VALUES = ['CredentialRejected', 'OutOfCredit', 'AccessDenied', 'ModelNotFound', 'RateLimited', 'Timeout', 'ConnectionFailed', 'ServerError', 'InvalidAnswer', 'Misconfigured', 'EndpointNotSupported', 'RequestRejected'] as const
export type ProviderFailureCause = (typeof PROVIDER_FAILURE_CAUSE_VALUES)[number]

/** A provider's status (from the last hour, see (ProviderStatus Status, string Reason) ProviderStabilityService.Classify(bool isEnabled, CircuitReason? open, long recentRequests, long recentProviderErrors)) and its last 24 hours. `Requests24h` and `RecentRequests` are the requests sent to the provider, those a fallback then answered included. `ErrorRate24h` counts every request that did not succeed; `ProviderErrorRate24h` only the provider's own failures. `P50FirstTokenMs`/`P95FirstTokenMs` are the provider's time to first token on streamed answers, without fallbacks or gateway time (see ProviderStabilityService); null when it streamed no answers. */
export interface ProviderHealthDto {
  id: string
  name: string
  type: ProviderType
  residency: DataResidency
  isEnabled: boolean
  isDrained: boolean
  circuitState: CircuitState
  requests24h: number
  errorRate24h: number
  fallbackRate24h: number
  /** The provider's time to first token on streamed answers; null when it streamed none. */
  p50FirstTokenMs: number | null
  p95FirstTokenMs: number | null
  /** Share of the last 24 h's requests that failed at the provider (5xx, timeouts, broken streams). */
  providerErrorRate24h: number
  /** Computed by the admin API from the last hour; see `statusReason`. */
  status: ProviderStatus
  statusReason: string
  recentRequests: number
  recentProviderErrors: number
}

/** A provider's last model-list check. */
export interface ProviderModelCheckDto {
  id: string
  name: string
  checkedAt: IsoDateTime | null
  error: string | null
}

/** A provider over the whole period. `Requests` are those sent to it and `ProviderErrors` those it failed, whether or not a fallback then answered; `Availability` is 1 minus its provider error rate. `Causes`: why, most frequent first (recorded from 0.16.0). `FallbackRate` is the share of the requests it answered that another provider had failed first. */
export interface ProviderRankDto {
  providerId: string
  name: string
  exists: boolean
  /** Requests sent to the provider, those a fallback then answered included. */
  requests: number
  /** Requests it failed, whether or not a fallback then answered. */
  providerErrors: number
  /** 1 − provider error rate over the period. */
  availability: number
  fallbackRate: number
  p50FirstTokenMs: number | null
  p95FirstTokenMs: number | null
  /** All failed attempts by cause, most frequent first. */
  causes: ProviderCauseDto[]
}

export interface ProviderRequest {
  name: string
  baseUrl: string
  type: ProviderType
  /** Amazon Bedrock: Bearer (a Bedrock API key) or AwsAccessKey. Vertex AI: GoogleServiceAccount. Gemini: Bearer. Other types: any of the rest. */
  authMode: ProviderAuthMode
  residency: DataResidency
  /** The endpoints an OpenAI-compatible server offers; other types serve what their API offers (ProviderTypes), so it is ignored for them. Omitted = unchanged (a new OpenAI-compatible server: chat, streaming and embeddings). */
  capabilities?: ProviderCapabilities[] | null
  timeoutSeconds?: number
  isEnabled?: boolean
  displayName?: string | null
  /** Write-only. On update: omitted/null = unchanged, "" = remove. AwsAccessKey: ACCESS_KEY_ID:SECRET_ACCESS_KEY, with :SESSION_TOKEN after it for temporary credentials. GoogleServiceAccount: the content of the service account's JSON key file. */
  credential?: string | null
  /** The provider's models follow the models.dev list price (each model can opt out). Omitted = unchanged (a new provider: on). */
  autoUpdatePrices?: boolean | null
  /** GDM only: convert its SEK list prices at Riksbanken's latest rate instead of Admin:GdmSekPerUsd. Omitted = unchanged (a new provider: off). */
  riksbankExchangeRate?: boolean | null
  /** The daily check disables models the provider no longer lists (docs/model-availability.md). Omitted = unchanged (a new provider: off). */
  disableUnlistedModels?: boolean | null
  /** The version that was changed, as the last answer gave it. If it is another one by now, nothing is saved: 409 with code changed_meanwhile. Omitted = saved whatever was changed meanwhile. A new item needs none. */
  version?: number | null
}

/** Provider figures per bucket and a ranking over the whole period (`GET /api/ops/providers/stats`). */
export interface ProviderStabilityDto {
  from: IsoDateTime
  to: IsoDateTime
  bucket: StatsBucket
  timeZone: string
  /** Most stable first. */
  providers: ProviderRankDto[]
  /** Only buckets with traffic. */
  buckets: ProviderBucketDto[]
}

/** What the admin UI shows for a provider (computed here so the UI never re-implements the thresholds). */
export const PROVIDER_STATUS_VALUES = ['Healthy', 'Degraded', 'Unhealthy', 'CircuitOpen', 'NoRecentTraffic', 'Disabled'] as const
export type ProviderStatus = (typeof PROVIDER_STATUS_VALUES)[number]

export const PROVIDER_TYPE_VALUES = ['OpenAI', 'AzureOpenAI', 'AzureAIFoundry', 'Anthropic', 'Ollama', 'OllamaCloud', 'OpenAICompatible', 'Gdm', 'Gemini', 'VertexAI', 'AmazonBedrock'] as const
export type ProviderType = (typeof PROVIDER_TYPE_VALUES)[number]

export const PROVISIONED_KEY_STATE_VALUES = ['Created', 'Existing', 'Revoked'] as const
export type ProvisionedKeyState = (typeof PROVISIONED_KEY_STATE_VALUES)[number]

/** Why a key that can use the old model cannot use the new one. */
export const REPLACE_KEY_LIMIT_VALUES = ['Model', 'Provider', 'Residency'] as const
export type ReplaceKeyLimit = (typeof REPLACE_KEY_LIMIT_VALUES)[number]

/** `UpdateKeys`: also add the new model to the keys that are limited to the old one. `DryRun`: change nothing, only answer what would change. */
export interface ReplaceModelRequest {
  replacementId: string
  /** Also add the new model to the keys whose allowed models name the old one only. */
  updateKeys?: boolean
  /** Change nothing, only answer what would change. */
  dryRun?: boolean
}

/** The routes and routing rules a replacement changes, and the keys that lose a model by it. */
export interface ReplaceModelResultDto {
  routes: InUseItem[]
  routingRules: InUseItem[]
  keys: ReplacedKey[]
}

/** A key that can use the old model but not the new one. `Updated`: the new model is (or would be) added to it. */
export interface ReplacedKey {
  id: string
  name: string
  team: string
  limit: ReplaceKeyLimit
  /** The new model is (or would be) added to it. */
  updated: boolean
}

/** Whether the gateways log every request. `Active`: logging is on right now (switched on and not expired). `Until`: when it switches itself off; null with `Active` = no time limit. */
export interface RequestLogSettingsDto {
  /** Logging every request is on right now. */
  active: boolean
  /** When it switches itself off; null while active = no time limit. */
  until: IsoDateTime | null
  updatedAt: IsoDateTime | null
}

/** Turns logging of every request on or off. `NoTimeLimit`: when switched on, it stays on until it is turned off; otherwise it switches itself off after TimeSpan GatewaySettingsService.RequestLogDuration. Ignored when switching off. */
export interface RequestLogSettingsRequest {
  logAllRequests: boolean
  noTimeLimit: boolean
}

export const REQUEST_OUTCOME_VALUES = ['Success', 'ProviderError', 'BudgetExceeded', 'RateLimited', 'PiiBlocked', 'Rejected', 'ClientCancelled'] as const
export type RequestOutcome = (typeof REQUEST_OUTCOME_VALUES)[number]

/** What an administrator imposes on a team's or a key's requests: a cap on output tokens, a system prompt placed before the client's, parameter defaults (used when the client leaves a parameter out) and overrides (always used). A key's values win over its team's (RequestPolicy? RequestPolicy.Merge(RequestPolicy? team, RequestPolicy? key)). Configuration, not conversation content. */
export interface RequestPolicy {
  /** Output tokens a request may ask for at most; a request that does not say gets this many. */
  maxOutputTokens?: number | null
  /** Instructions placed before the client's system prompt or instructions. */
  systemPrompt?: string | null
  /** Request parameters set when the client leaves them out (e.g. `temperature`, `reasoning_effort`). */
  defaults?: Record<string, unknown> | null
  /** Request parameters always set, whatever the client sent. */
  overrides?: Record<string, unknown> | null
}

/** Retention settings and job state. `UsageRetainedFrom`: the oldest instant usage records cover (before it only monthly totals exist; null until the first removal). `NextUsageCutoff`: usage, refused-credential and alert rows before it go at the next run with today's settings. `NextAuditCutoff`: the same for audit entries; null when they are kept for ever. */
export interface RetentionSettingsDto {
  usageRetentionDays: number
  /** null = audit entries are kept for ever. */
  auditRetentionDays: number | null
  /** The oldest instant usage records cover; before it only monthly totals exist. */
  usageRetainedFrom: IsoDateTime | null
  nextUsageCutoff: IsoDateTime
  nextAuditCutoff: IsoDateTime | null
  enabled: boolean
  nextRunAt: IsoDateTime | null
  running: boolean
  lastRunAt: IsoDateTime | null
  lastRunDeleted: number | null
  lastRunError: string | null
  version: number
}

export interface RetentionSettingsRequest {
  usageRetentionDays: number
  auditRetentionDays?: number | null
  /** The version that was changed, as the last answer gave it. If it is another one by now, nothing is saved: 409 with code changed_meanwhile. Omitted = saved whatever was changed meanwhile. A new item needs none. */
  version?: number | null
}

export const REVEAL_PURPOSE_VALUES = ['Reveal', 'Copy'] as const
export type RevealPurpose = (typeof REVEAL_PURPOSE_VALUES)[number]

export interface RevealRequest {
  purpose?: RevealPurpose
}

export interface RotateRequest {
  mode?: KeyRotationMode
  /** When the new key expires. Omitted = when the old one does, unless neverExpires. */
  expiresAt?: IsoDateTime | null
  neverExpires?: boolean
}

export interface RouteDto {
  id: string
  name: string
  description: string | null
  kind: ModelKind
  isEnabled: boolean
  targets: RouteTargetDto[]
  version: number
}

export interface RouteRequest {
  name: string
  kind: ModelKind
  targets: TargetRequest[]
  description?: string | null
  isEnabled?: boolean
  /** The version that was changed, as the last answer gave it. If it is another one by now, nothing is saved: 409 with code changed_meanwhile. Omitted = saved whatever was changed meanwhile. A new item needs none. */
  version?: number | null
}

/** `Problem`: why the target gets no requests or no answer now; null when it works. */
export interface RouteTargetDto {
  modelId: string
  modelName: string | null
  providerName: string | null
  residency: DataResidency | null
  priority: number
  weight: number
  problem: TargetProblem | null
}

/** The on/off switch of a rule. */
export interface RoutingRuleEnabledRequest {
  isEnabled: boolean
}

export interface RoutingRuleReassignRequest {
  scope: RoutingScope
  scopeIds?: string[] | null
  /** Enable the rule again (default). */
  enable?: boolean
}

/** Order within one scope (all key rules, all team rules, ...); rules shared by several owners keep one priority. */
export interface RoutingRuleReorderRequest {
  scope: RoutingScope
  /** Rule ids in the order they should be checked. */
  ruleIds: string[]
}

export interface RoutingRuleRequest {
  name: string
  scope: RoutingScope
  targets: RuleTargetRequest[]
  scopeIds?: string[] | null
  description?: string | null
  isEnabled?: boolean
  priority?: number
  condition?: string | null
  chain?: boolean
  fallbacks?: string[] | null
  /** The version that was changed, as the last answer gave it. If it is another one by now, nothing is saved: 409 with code changed_meanwhile. Omitted = saved whatever was changed meanwhile. A new item needs none. */
  version?: number | null
}

/** `Draft`: a rule that is not saved, tested together with the stored ones as if it were; `DraftId` is the stored rule it would replace, left out for a new rule. A draft that could not be saved is refused as saving it would be. */
export interface RoutingRuleTestRequest {
  model: string
  endpoint?: string | null
  headers?: Record<string, string> | null
  params?: Record<string, unknown> | null
  keyId?: string | null
  teamId?: string | null
  departmentId?: string | null
  budgetUsed?: number | null
  tokensUsed?: number | null
  piiDetected?: boolean | null
  promptTokens?: number | null
  seed?: number | null
  draft?: RoutingRuleRequest | null
  /** The saved rule the draft replaces. */
  draftId?: string | null
}

export const ROUTING_SCOPE_VALUES = ['VirtualKey', 'Team', 'Department', 'Global'] as const
export type RoutingScope = (typeof ROUTING_SCOPE_VALUES)[number]

export interface RuleEvaluationView {
  ruleId: string
  name: string
  scope: string
  priority: number
  chainStep: number
  model: string
  outcome: string
  trace: TraceView[]
}

/** A target or fallback that exists but gets no answer now. */
export interface RuleModelProblem {
  model: string
  problem: TargetProblem
}

export interface RuleOwnerView {
  id: string
  name: string | null
}

export interface RuleProblem {
  message: string
  position: number | null
  length: number | null
}

export interface RuleTargetRequest {
  model: string
  weight?: number
}

export interface RuleTargetView {
  /** A route alias or model name. */
  model: string
  weight: number
}

export interface RuleTestResult {
  matched: boolean
  primaryModel: string | null
  models: ModelInfoView[]
  applied: AppliedRuleView[]
  chainLimitReached: boolean
  evaluation: RuleEvaluationView[]
  ignoredRules: IgnoredRuleView[]
  note: string
}

/** `ScopeIds`/`Owners`: the keys, teams or departments a non-global rule is shared by (an owner's name is null when it no longer exists). `IsOrphaned`: none of them exists any more. Such a rule never applies (and cannot be enabled) until it is reassigned. `IsTemplate`: a shipped example, disabled until adopted. `MissingModels`: targets or fallbacks that do not exist; the rule cannot be enabled until they do. `ValidationErrors` lists why the gateway ignores an enabled rule. `UnavailableModels`: targets or fallbacks that exist but get no answer now. */
export interface RuleView {
  id: string
  /** The rule's title. */
  name: string
  description: string | null
  isEnabled: boolean
  /** A shipped example rule, off until someone adopts it. Editing or enabling it makes it an ordinary rule. */
  isTemplate: boolean
  /** Lower is checked first within a scope. */
  priority: number
  scope: string
  /** The keys, teams or departments (of the scope's kind) the rule is shared by; empty for global rules. */
  scopeIds: string[]
  owners: RuleOwnerView[]
  /** None of the rule's keys/teams/departments exists any more: the rule never applies until it is reassigned. */
  isOrphaned: boolean
  condition: string
  chain: boolean
  targets: RuleTargetView[]
  fallbacks: string[]
  /** Targets or fallbacks that do not exist; the rule cannot be enabled until they do. */
  missingModels: string[]
  validationErrors: RuleProblem[]
  /** Targets or fallbacks that exist but get no answer now. */
  unavailableModels: RuleModelProblem[]
  createdAt: IsoDateTime
  updatedAt: IsoDateTime
  version: number
}

/** The client secret as the API shows it: never the value, encrypted or not. `Unreadable`: one is stored that the key ring cannot unprotect (sign-in is then not configured). `Locked`: the deployment sets it. */
export interface SignInSecretStatus {
  set: boolean
  source: string
  setAt: IsoDateTime | null
  /** `yyyy-mm-dd`, a reminder entered with a stored secret; null for a deployment secret. */
  expiresOn: string | null
  unreadable: boolean
  locked: boolean
}

/** The admin console's sign-in values (`GET /api/settings/sign-in`): each with its source (SignInValueSources), and of the client secret only whether it is set and when. `UpdatedAt`: when the stored values last changed. */
export interface SignInSettingsDto {
  authority: SignInValueOfstring
  clientId: SignInValueOfstring
  clientSecret: SignInSecretStatus
  roleClaim: SignInValueOfstring
  departmentClaim: SignInValueOfstring
  teamClaim: SignInValueOfstring
  groupClaim: SignInValueOfstring
  extraScopes: SignInValueOfIReadOnlyListOfstring
  updatedAt: IsoDateTime | null
}

/** One effective sign-in value and its source (SignInValueSources). bool SignInValue&lt;T&gt;.Locked: the deployment sets it, so setup mode shows it and cannot change it. */
export interface SignInValueOfIReadOnlyListOfstring {
  value: string[] | null
  source: string
  locked: boolean
}

/** One effective sign-in value and its source (SignInValueSources). bool SignInValue&lt;T&gt;.Locked: the deployment sets it, so setup mode shows it and cannot change it. */
export interface SignInValueOfstring {
  value: string | null
  source: string
  locked: boolean
}

/** The width of a time-series bucket in `/api/ops/providers/stats` (case-insensitive). */
export const STATS_BUCKET_VALUES = ['Hour', 'Day'] as const
export type StatsBucket = (typeof STATS_BUCKET_VALUES)[number]

export const TARGET_PROBLEM_VALUES = ['ModelDisabled', 'ProviderDisabled', 'ProviderDrained', 'NotListed', 'RouteDisabled', 'RouteWithoutTarget'] as const
export type TargetProblem = (typeof TARGET_PROBLEM_VALUES)[number]

export interface TargetRequest {
  modelId: string
  priority: number
  weight: number
}

export interface TeamDto {
  id: string
  departmentId: string
  departmentName: string | null
  name: string
  description: string | null
  isActive: boolean
  keyCount: number
  createdAt: IsoDateTime
  requestPolicy: RequestPolicy | null
  /** Matched against team admins' teamCodes claim; null = the team has no team admins. */
  code: string | null
  version: number
}

export interface TeamRequest {
  departmentId: string
  name: string
  description?: string | null
  isActive?: boolean
  requestPolicy?: RequestPolicy | null
  /** Matched against team admins' teamCodes claim. Omitted = unchanged; "" clears it. */
  code?: string | null
  /** The version that was changed, as the last answer gave it. If it is another one by now, nothing is saved: 409 with code changed_meanwhile. Omitted = saved whatever was changed meanwhile. A new item needs none. */
  version?: number | null
}

export interface TraceView {
  text: string
  leftValue: string | null
  /** null = the comparison could not be evaluated (for example a header that was not sent). */
  result: boolean | null
}

/** A model its provider no longer lists, with what it affects. */
export interface UnlistedModelDto {
  id: string
  name: string
  publicName: string
  providerId: string
  providerName: string
  upstreamModel: string
  kind: ModelKind
  isEnabled: boolean
  unlistedSince: IsoDateTime
  acknowledged: boolean
  severity: UnlistedSeverity
  routes: UnlistedModelUse[]
  routingRules: UnlistedModelUse[]
  /** Keys that are not revoked naming the model in their allowed models. */
  keys: number
  /** Requests it served or failed in the last 7 days. */
  requests7d: number
}

/** A route or routing rule that uses an unlisted model, and whether it still has a working target. */
export interface UnlistedModelUse {
  id: string
  name: string
  isEnabled: boolean
  /** Some target (or fallback) other than unlisted or disabled models still works. */
  hasWorkingTarget: boolean
}

/** How serious an unlisted model is (docs/model-availability.md, <i>What an unlisted model affects</i>). */
export const UNLISTED_SEVERITY_VALUES = ['Notice', 'Warning', 'Critical'] as const
export type UnlistedSeverity = (typeof UNLISTED_SEVERITY_VALUES)[number]

export interface UsageMetricsBucketDto {
  start: IsoDateTime
  requests: number
  successes: number
  providerErrors: number
  refused: number
  cancelled: number
  fallbacks: number
  costUsd: number
  inputTokens: number
  cachedInputTokens: number
  outputTokens: number
  latency: LatencyStatsDto
  overhead: LatencyStatsDto
  firstTokenAvgMs: number | null
  firstTokenP95Ms: number | null
  tokensPerSecond: number | null
}

/** `/api/usage/metrics`: the Usage dashboard. Cost is in USD. `RecordsFrom` is set when the period reaches back before the oldest kept usage record; the figures start there. */
export interface UsageMetricsDto {
  from: IsoDateTime
  to: IsoDateTime
  bucket: string
  timeZone: string
  /** Set when the period reaches back before the oldest kept usage record; the figures start there. */
  recordsFrom: IsoDateTime | null
  totals: UsageMetricsTotalsDto
  buckets: UsageMetricsBucketDto[]
  models: UsageModelSeriesDto[]
}

export interface UsageMetricsTotalsDto {
  requests: number
  successes: number
  providerErrors: number
  /** Refused by the gateway: over budget, rate limited, PII blocked or rejected. */
  refused: number
  cancelled: number
  fallbacks: number
  costUsd: number
  inputTokens: number
  cachedInputTokens: number
  outputTokens: number
  /** Cached ÷ input tokens (0-1); null without input tokens. */
  cacheHitRate: number | null
  latency: LatencyStatsDto
  /** The gateway's own time: latency minus time spent waiting on providers. */
  overhead: LatencyStatsDto
  firstToken: FirstTokenStatsDto
  /** Output tokens per second of provider time. */
  tokensPerSecond: number | null
}

/** A requested model's requests and cost per bucket (aligned with the buckets); a null model is all the others together. */
export interface UsageModelSeriesDto {
  /** Null for all other models together. */
  model: string | null
  requests: number
  costUsd: number
  requestsPerBucket: number[]
  costUsdPerBucket: number[]
}

export interface UsageRequestDto {
  requestId: string
  timestamp: IsoDateTime
  keyPrefix: string
  keyName: string
  teamName: string
  departmentName: string
  endpoint: string
  requestedModel: string
  providerName: string | null
  upstreamModel: string | null
  inputTokens: number
  cachedInputTokens: number
  outputTokens: number
  latencyMs: number
  statusCode: number
  outcome: RequestOutcome
  fallbackCount: number
  streamed: boolean
  piiActionApplied: PiiPolicy | null
  piiCategories: string | null
  errorCode: string | null
  /** The routing rule that decided where the request went (the last one when rules were chained); null when none applied. */
  routingRuleId: string | null
  routingRuleName: string | null
  costUsd: number
  /** Time spent waiting on providers (failed fallback attempts included); null when no provider was called. */
  upstreamMs: number | null
  /** Streamed answers: time until the first event reached the client. */
  timeToFirstTokenMs: number | null
  /** What the content guard flagged, e.g. request:prompt_injection or answer:S1 (categories only). */
  guardFlags: string | null
  /** Streamed answers: from sending the request to the provider that answered until its first event (no fallbacks, no gateway time). */
  providerFirstTokenMs: number | null
  /** The integration's credential key that made the request as this key (x-fors-on-behalf-of); null when the key was used itself. */
  viaKeyId: string | null
  /** The client's opaque run id and step (x-fors-run-id, x-fors-step). */
  runId: string | null
  step: string | null
  /** Parts of the input and output tokens (0 on requests from before they were stored), and pictures generated. */
  cacheWriteInputTokens: number
  reasoningTokens: number
  audioInputTokens: number
  audioOutputTokens: number
  images: number
}

/** `MonthlyTotalsBefore` is set when the period reaches back before the oldest kept usage record (data retention): usage before that instant comes from monthly totals, whole months that overlap the period, and grouping by day shows those months as `yyyy-MM`. */
export interface UsageSummaryDto {
  from: IsoDateTime
  to: IsoDateTime
  totalCostUsd: number
  totalRequests: number
  totalInputTokens: number
  totalOutputTokens: number
  totalErrors: number
  rows: UsageSummaryRow[]
  /** Set when the period reaches before the oldest kept record: usage before it comes from whole-month totals. */
  monthlyTotalsBefore: IsoDateTime | null
}

export interface UsageSummaryRow {
  key: string
  label: string
  requests: number
  inputTokens: number
  outputTokens: number
  costUsd: number
  errors: number
  fallbacks: number
}

/** The gateway's usage writer: queued records, the batch being written, the last successful write, failures in a row, and `JournaledBatches`, batches the database refused that the usage journal holds until it takes them. */
export interface UsageWriterStatus {
  queueDepth: number
  capacity: number
  inFlightRecords: number
  lastWriteAt: IsoDateTime | null
  consecutiveFailures: number
  journaledBatches: number
}

export interface VariableView {
  name: string
  type: string
}

/** The running version and the newest release. `DevelopmentBuild`: built locally, not from a release tag, so it is never reported as out of date. `CheckEnabled`: false when `Admin:CheckForReleases` is off. `Latest`: null before the first successful check, when the check is off, or when the repository has no releases. `CheckFailed`: the last attempt failed; `Latest` is then what an earlier check found, if anything. */
export interface VersionInfoDto {
  /** The running admin API's version, for example 0.6.1 (0.0.0-local for a local build). */
  version: string
  /** Built locally, not from a release tag: never reported as out of date. */
  developmentBuild: boolean
  /** False when Admin:CheckForReleases is off. */
  checkEnabled: boolean
  latest: LatestReleaseDto | null
  updateAvailable: boolean
  checkedAt: IsoDateTime | null
  /** The last check failed; latest is then what an earlier check found, if anything. */
  checkFailed: boolean
}

export interface VersionsDto {
  adminApi: string | null
  gateway: string | null
  schema: string
}
