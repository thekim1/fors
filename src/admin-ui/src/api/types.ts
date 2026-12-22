/**
 * Types for the admin API. Mirrors docs/admin-api.md exactly (camelCase, enums as strings,
 * ISO-8601 timestamps, money in USD).
 */

// ---------- Enums ----------
export const DATA_RESIDENCIES = ['OnPrem', 'Eu', 'External'] as const
export type DataResidency = (typeof DATA_RESIDENCIES)[number]

export const PROVIDER_TYPES = [
  'OpenAI',
  'AzureOpenAI',
  'AzureAIFoundry',
  'Anthropic',
  'Ollama',
  'OllamaCloud',
  'OpenAICompatible',
  'Gdm',
] as const
export type ProviderType = (typeof PROVIDER_TYPES)[number]

export const PROVIDER_AUTH_MODES = ['None', 'Bearer', 'ApiKeyHeader', 'XApiKeyHeader'] as const
export type ProviderAuthMode = (typeof PROVIDER_AUTH_MODES)[number]

export const PROVIDER_CAPABILITIES = [
  'ChatCompletions',
  'Embeddings',
  'Responses',
  'AnthropicMessages',
  'Streaming',
  'AudioTranscriptions',
  'Realtime',
  'Images',
  'Rerank',
  'AudioTranslations',
  'AudioSpeech',
  'DocumentConversion',
  'Decision',
  'Forecast',
  'VllmRealtime',
] as const
export type ProviderCapability = (typeof PROVIDER_CAPABILITIES)[number]

export const MODEL_KINDS = [
  'Chat',
  'Embedding',
  'Transcription',
  'Realtime',
  'SpeechTranslation',
  'Image',
  'Rerank',
  'SpeechSynthesis',
  'DocumentConversion',
  'Decision',
  'Forecast',
] as const
export type ModelKind = (typeof MODEL_KINDS)[number]

export const PARAMETER_PROFILES = ['Standard', 'OpenAIReasoning'] as const
export type ParameterProfile = (typeof PARAMETER_PROFILES)[number]

export const PII_POLICIES = ['Off', 'Allow', 'Redact', 'Block', 'RerouteToOnPrem'] as const
export type PiiPolicy = (typeof PII_POLICIES)[number]
export const CONTENT_GUARD_POLICIES = ['Off', 'Record', 'Block'] as const
/** The on-prem content guard per key: off, record what it flags, or refuse it. */
export type ContentGuardPolicy = (typeof CONTENT_GUARD_POLICIES)[number]

export const ATTACHMENT_POLICIES = ['Allowed', 'ImagesOnly', 'None'] as const
export type AttachmentPolicy = (typeof ATTACHMENT_POLICIES)[number]

export const BUDGET_SCOPES = ['Department', 'Team', 'VirtualKey'] as const
export type BudgetScope = (typeof BUDGET_SCOPES)[number]

export const BUDGET_PERIODS = ['Hourly', 'Daily', 'Weekly', 'Monthly', 'Quarterly', 'Yearly'] as const
export type BudgetPeriod = (typeof BUDGET_PERIODS)[number]
/** Usd: a cost budget; Tokens: a quota of input plus output tokens (for zero-cost on-prem models). */
export type BudgetUnit = 'Usd' | 'Tokens'

export const KEY_ROTATION_MODES = ['RevokeImmediately', 'Grace24Hours', 'Grace7Days'] as const
export type KeyRotationMode = (typeof KEY_ROTATION_MODES)[number]

export const KEY_STATUSES = ['Active', 'InGracePeriod', 'Expired', 'Revoked', 'Disabled'] as const
export type KeyStatus = (typeof KEY_STATUSES)[number]

export const REQUEST_OUTCOMES = [
  'Success',
  'ProviderError',
  'BudgetExceeded',
  'RateLimited',
  'PiiBlocked',
  'Rejected',
  'ClientCancelled',
] as const
export type RequestOutcome = (typeof REQUEST_OUTCOMES)[number]

export const CIRCUIT_STATES = ['Closed', 'Open'] as const
export type CircuitState = (typeof CIRCUIT_STATES)[number]

export const HEALTH_STATUSES = ['Healthy', 'Degraded', 'Unhealthy'] as const
export type HealthStatus = (typeof HEALTH_STATUSES)[number]

export const PROVIDER_STATUSES = ['Healthy', 'Degraded', 'Unhealthy', 'CircuitOpen', 'NoRecentTraffic', 'Disabled'] as const
export type ProviderStatus = (typeof PROVIDER_STATUSES)[number]

export const ROLES = ['gateway-admin', 'department-admin', 'viewer', 'team-admin'] as const
export type Role = (typeof ROLES)[number]

/** ISO-8601 timestamp with offset. */
export type IsoDateTime = string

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

/** What the console shows as its owner (GET /bff/branding, readable before sign-in). */
export interface Branding {
  /** Shown under the product name; empty shows none. */
  organisationName: string
  /** Where to load the logo from; null shows the built-in icon. */
  logoUrl: string | null
  updatedAt: IsoDateTime | null
}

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
export interface Department {
  id: string
  name: string
  costCenterCode: string
  isActive: boolean
  teamCount: number
  createdAt: IsoDateTime
  /** Values of the identity provider's group claim whose members get this department's scope at sign-in. */
  memberGroups: string[]
}
export interface CreateDepartmentRequest {
  name: string
  costCenterCode: string
  memberGroups?: string[]
}
export interface UpdateDepartmentRequest {
  name: string
  costCenterCode: string
  isActive: boolean
  /** Omitted = unchanged; [] clears. */
  memberGroups?: string[]
}

/** What an administrator imposes on a team's or key's requests; a key's values win over its team's. */
export interface RequestPolicy {
  maxOutputTokens?: number | null
  systemPrompt?: string | null
  /** Parameters set when a request leaves them out. */
  defaults?: Record<string, unknown> | null
  /** Parameters always set. */
  overrides?: Record<string, unknown> | null
}

export interface Team {
  id: string
  departmentId: string
  departmentName: string
  name: string
  description: string | null
  isActive: boolean
  keyCount: number
  createdAt: IsoDateTime
  requestPolicy?: RequestPolicy | null
  /** Matched against team admins' teamCodes claim; null = the team has no team admins. */
  code?: string | null
}
export interface CreateTeamRequest {
  departmentId: string
  name: string
  description?: string | null
  /** Omitted = none; {} = none. */
  requestPolicy?: RequestPolicy
  code?: string | null
}
export interface UpdateTeamRequest {
  name: string
  description?: string | null
  isActive: boolean
  /** Omitted = unchanged; {} clears it. */
  requestPolicy?: RequestPolicy
  /** Omitted = unchanged; '' clears it. */
  code?: string
}

// ---------- Virtual keys ----------
export interface VirtualKey {
  id: string
  teamId: string
  teamName: string
  departmentId: string
  departmentName: string
  name: string
  description: string | null
  prefix: string
  status: KeyStatus
  isEnabled: boolean
  createdAt: IsoDateTime
  createdBy: string | null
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
  /** Requests in flight at once across all gateway instances; null = no limit. */
  maxConcurrentRequests?: number | null
  requestPolicy?: RequestPolicy | null
  /** Omitted by older servers = Off. */
  contentGuardPolicy?: ContentGuardPolicy
  rotatedToKeyId: string | null
  /** True when the full key is stored encrypted and a gateway-admin can reveal it. */
  canReveal?: boolean
  /** Client addresses (single IPs or CIDR networks) the key may be used from. Empty = any address. */
  allowedIpRanges?: string[]
  /** Tools the provider runs itself (web search, MCP, ...). False: only function tools. */
  allowProviderTools?: boolean
  /** Conversations kept at the provider (store, background, conversations). False: refused, Responses get store: false. */
  allowProviderStorage?: boolean
  /** Every request must send x-fors-max-residency (400 otherwise). */
  requireMaxResidency?: boolean
  /** The integration the key belongs to (docs/integrations.md); null for an ordinary key. */
  integrationId?: string | null
  integrationName?: string | null
  /** Assigned keys are used only through the integration; credential keys are the integration's own. */
  integrationRole?: IntegrationRole
  /** What a credential key may do on the Integration API. */
  integrationScopes?: string[]
}

export const INTEGRATION_ROLES = ['None', 'Credential', 'Assigned'] as const
export type IntegrationRole = (typeof INTEGRATION_ROLES)[number]

export interface KeyFilter {
  teamId?: string
  departmentId?: string
  status?: KeyStatus
  integrationId?: string
}

// ---------- Integrations ----------
export interface Integration {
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
}

export interface IntegrationRequest {
  name: string
  ownerTeamId: string
  description?: string | null
  isActive?: boolean
}

/** A manifest offered as a starting point (docs/integrations.md, "Provisioning from a manifest"). */
export interface IntegrationPreset {
  id: string
  title: string
  description: string | null
  /** The file as written, to edit before previewing. */
  manifest: string
}

export type ImportedKeyState = 'Created' | 'Existing' | 'Revoked'

export interface ImportedKey {
  name: string
  /** Null in a preview of a key that would be created. */
  id: string | null
  prefix: string | null
  state: ImportedKeyState
  /** Only in the answer to the import that created the key; never again. */
  secret: string | null
}

/** What an import created, or a preview would create; nothing that exists is changed. */
export interface IntegrationImportResult {
  integrationId: string | null
  integrationName: string
  createdIntegration: boolean
  createdTeam: boolean
  createdDepartment: boolean
  /** The manifest names no owner, so the new integration gets a team (and department) made from its name; a warning says which. */
  defaultOwner: boolean
  keys: ImportedKey[]
  /** Existing settings that differ from the manifest, which were not changed, and where a default owner placed the integration. */
  warnings: string[]
}

export interface IntegrationOptions {
  scopes: string[]
  roles: IntegrationRole[]
}

export interface CreateKeyRequest {
  teamId: string
  name: string
  description?: string | null
  expiresAt?: IsoDateTime | null
  allowedModels: string[]
  allowedResidencies: DataResidency[]
  /** Provider account names the key may use. Empty = all; omitted = unchanged. */
  allowedProviders?: string[]
  piiPolicy: PiiPolicy
  /** Omitted = Allowed on create, unchanged on update. */
  attachmentPolicy?: AttachmentPolicy
  requestsPerMinute?: number | null
  tokensPerMinute?: number | null
  maxConcurrentRequests?: number | null
  /** Omitted = unchanged on update; {} clears it. */
  requestPolicy?: RequestPolicy
  /** Omitted = Off on create, unchanged on update. */
  contentGuardPolicy?: ContentGuardPolicy
  /** Single IPs or CIDR networks. Empty = any address; omitted = unchanged. */
  allowedIpRanges?: string[]
  /** Omitted = false on create, unchanged on update. */
  allowProviderTools?: boolean
  allowProviderStorage?: boolean
  requireMaxResidency?: boolean
  /** Create only: the integration the key belongs to. */
  integrationId?: string | null
  /** Create only: Assigned (default with an integration) or Credential (gateway admins, owner team). */
  integrationRole?: IntegrationRole | null
  /** Credential keys, gateway admins only. Omitted = none on create, unchanged on update. */
  integrationScopes?: string[]
}

export interface CreateKeyResponse {
  key: VirtualKey
  /** Shown once, never retrievable again; null for a key assigned to an integration, which has no secret. */
  secret: string | null
}

export interface UpdateKeyRequest {
  name: string
  description?: string | null
  expiresAt?: IsoDateTime | null
  allowedModels: string[]
  allowedResidencies: DataResidency[]
  allowedProviders?: string[]
  piiPolicy: PiiPolicy
  /** Omitted = Allowed on create, unchanged on update. */
  attachmentPolicy?: AttachmentPolicy
  requestsPerMinute?: number | null
  tokensPerMinute?: number | null
  maxConcurrentRequests?: number | null
  requestPolicy?: RequestPolicy
  contentGuardPolicy?: ContentGuardPolicy
  allowedIpRanges?: string[]
  allowProviderTools?: boolean
  allowProviderStorage?: boolean
  requireMaxResidency?: boolean
  isEnabled: boolean
  /** Credential keys, gateway admins only. Omitted = unchanged. */
  integrationScopes?: string[]
}

export interface RotateKeyRequest {
  mode: KeyRotationMode
  /** When the new key expires; omitted = when the old one does, unless neverExpires. */
  expiresAt?: IsoDateTime
  neverExpires?: boolean
}

export interface RotateKeyResponse {
  key: VirtualKey
  secret: string
  previousKey: VirtualKey
}

// ---------- Data API access ----------
/** Data API permissions (consumer classes); the order is the canonical one the API stores them in. */
export const DATA_PERMISSIONS = ['usage.aggregate', 'usage.detail', 'security.read', 'catalog.read'] as const
export type DataPermission = (typeof DATA_PERMISSIONS)[number]

export interface DataAccessSettings {
  /** The Data API's public address; null when the admin API has no DataApi:PublicUrl. */
  dataApiUrl: string | null
  permissions: DataPermission[]
}

/** A key for the read-only Data API. Status is Active, Expired or Revoked. */
export interface DataApiKey {
  id: string
  name: string
  description: string | null
  prefix: string
  permissions: DataPermission[]
  status: KeyStatus
  createdAt: IsoDateTime
  createdBy: string | null
  expiresAt: IsoDateTime | null
  revokedAt: IsoDateTime | null
  /** Approximate: the Data API records use at most every five minutes. */
  lastUsedAt: IsoDateTime | null
}

export interface DataApiKeyRequest {
  name: string
  description?: string | null
  permissions: DataPermission[]
  expiresAt?: IsoDateTime | null
}

export interface CreateDataApiKeyResponse {
  key: DataApiKey
  /** Shown once, never retrievable again. */
  secret: string
}

// ---------- Providers, models, routes ----------
export interface Provider {
  id: string
  name: string
  displayName: string | null
  type: ProviderType
  baseUrl: string
  authMode: ProviderAuthMode
  hasCredential: boolean
  residency: DataResidency
  capabilities: ProviderCapability[]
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
  riksbankExchangeRate?: boolean
  /** The nightly check disables models the provider no longer lists when their routes keep a working target (docs/model-availability.md). */
  disableUnlistedModels?: boolean
  /** When the provider's model list was last read completely; null before the first check. */
  modelsCheckedAt?: IsoDateTime | null
  /** Why the last attempt to read the model list failed; null after a complete listing. */
  modelsCheckError?: string | null
  /** Models the provider no longer lists, acknowledged ones not counted. */
  unlistedCount?: number
}

export interface ProviderRequest {
  name: string
  displayName?: string | null
  type: ProviderType
  baseUrl: string
  authMode: ProviderAuthMode
  /** Write-only. On update: omitted/null = unchanged, "" = remove. */
  credential?: string | null
  residency: DataResidency
  /** Only for an OpenAI-compatible server: the endpoints it offers. Other types serve what their API offers. Omitted = unchanged. */
  capabilities?: ProviderCapability[]
  timeoutSeconds: number
  isEnabled: boolean
  /** Optional; omitted keeps it (a new provider: on). */
  autoUpdatePrices?: boolean
  /** GDM only. Optional; omitted keeps it (a new provider: off). */
  riksbankExchangeRate?: boolean
  /** Optional; omitted keeps it (a new provider: off). */
  disableUnlistedModels?: boolean
}

export interface DrainRequest {
  drained: boolean
}

export interface Price {
  inputPerMillionUsd: number
  cachedInputPerMillionUsd: number
  outputPerMillionUsd: number
  /** Speech-to-text models billed by duration (Whisper). */
  audioPerMinuteUsd: number
  /** Audio tokens of realtime and gpt-4o-transcribe models; 0 bills them as text tokens. */
  audioInputPerMillionUsd: number
  audioOutputPerMillionUsd: number
  /** Image models billed per picture (DALL·E, FLUX). Token-billed image models (gpt-image-1) use the token prices. */
  perImageUsd: number
  /** Document models billed per converted page (GDM docling). */
  perPageUsd: number
  /** Image models billed per generated megapixel (GDM FLUX). */
  perMegapixelUsd: number
  /** Prompt-cache writes (Anthropic); null bills them at the input price. */
  cacheWriteInputPerMillionUsd: number | null
  effectiveFrom: IsoDateTime
  /** Where the price came from, e.g. `models.dev anthropic/claude-opus-4-5`; null when an admin entered it. */
  source: string | null
}

export interface NewPrice {
  inputPerMillionUsd: number
  cachedInputPerMillionUsd: number
  outputPerMillionUsd: number
  /** Optional, defaults to 0. */
  audioPerMinuteUsd?: number
  /** Optional, defaults to 0 (audio tokens billed as text tokens). */
  audioInputPerMillionUsd?: number
  audioOutputPerMillionUsd?: number
  /** Optional, defaults to 0. */
  perImageUsd?: number
  /** Optional, defaults to 0. */
  perPageUsd?: number
  /** Optional, defaults to 0. */
  perMegapixelUsd?: number
  /** Optional, defaults to null (cache writes billed at the input price). */
  cacheWriteInputPerMillionUsd?: number | null
  /** Optional, defaults to now. */
  effectiveFrom?: IsoDateTime | null
}

export interface Model {
  id: string
  providerId: string
  providerName: string
  residency: DataResidency
  name: string
  upstreamModel: string
  kind: ModelKind
  parameterProfile: ParameterProfile
  contextWindow: number | null
  /** The most output tokens one answer can have; null = not known. At most the context window. */
  maxOutputTokens?: number | null
  isEnabled: boolean
  features: string[]
  currentPrice: Price | null
  /** What clients call the model: its name, or provider/name when another provider has a model of the same name. */
  publicName: string
  /** What the model is good for, shown in the catalogue; filled from models.dev when empty. */
  description: string | null
  /** The price follows the models.dev list price when the model is listed and its provider allows it. */
  autoUpdatePrice: boolean
  /**
   * List: follows the models.dev price (no prices by hand). Unlisted: not in models.dev, priced by hand until it is.
   * Manual: automatic prices are off for the model, its provider or the gateway.
   */
  priceMode: PriceMode
  /** The model's models.dev entry (provider/model); null when it has none. */
  priceListKey: string | null
  /** The model behind an Azure deployment (gpt-4.1 behind prod-chat); null when upstreamModel is the model. */
  baseModel: string | null
  /** Where the model processes data when it differs from its provider; null = the provider's. `residency` is the one in effect. */
  residencyOverride: DataResidency | null
  /** The publisher of the model behind a Foundry deployment (Cohere), from discovery. */
  publisher: string | null
  /** A Foundry reranker's request base URL as set; null = derived from the publisher. */
  requestBaseUrl: string | null
  /** How a Foundry reranker sends the provider's credential; null = as the provider does. */
  requestAuthMode: ProviderAuthMode | null
  /** Where a Foundry reranker is called (the gateway appends /rerank); null when it has no address or is not one. */
  rerankBaseUrl: string | null
  /** Since when the provider no longer lists the model; null while it does (docs/model-availability.md). */
  unlistedSince?: IsoDateTime | null
  /** An admin keeps the unlisted model as it is. */
  unlistedAcknowledged?: boolean
  /** The retirement date in effect, yyyy-mm-dd: the admin's, else the provider's; null without one. */
  retiresOn?: string | null
  /** The retirement date an admin set; null = the provider's applies. */
  retiresOnOverride?: string | null
  /** The retirement date the provider publishes. */
  providerRetiresOn?: string | null
}

/** How serious an unlisted model is: Critical when a route or rule using it has no working target left. */
export type UnlistedSeverity = 'Critical' | 'Warning' | 'Notice'

/** A route or routing rule that uses an unlisted model. */
export interface UnlistedModelUse {
  id: string
  name: string
  isEnabled: boolean
  /** Some target (or fallback) other than unlisted or disabled models still works. */
  hasWorkingTarget: boolean
}

/** A model its provider no longer lists, with what it affects (GET /api/models/unlisted). */
export interface UnlistedModel {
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

/** POST /api/providers/{id}/discover-models. */
export interface DiscoveryResult {
  models: DiscoveredModel[]
  unlisted: UnlistedModel[]
}

export interface ReplaceModelRequest {
  replacementId: string
  /** Also add the new model to the keys whose allowed models name the old one only. */
  updateKeys?: boolean
  /** Change nothing, only answer what would change. */
  dryRun?: boolean
}

/** A key that can use the old model but not the new one, and the limit that decides it. */
export interface ReplacedKey {
  id: string
  name: string
  team: string
  limit: 'Model' | 'Provider' | 'Residency'
  /** The new model is (or would be) added to it. */
  updated: boolean
}

export interface ReplaceModelResult {
  routes: { id: string; name: string }[]
  routingRules: { id: string; name: string }[]
  keys: ReplacedKey[]
}

/** The nightly model availability check; the run figures are the answering admin API instance's. */
export interface ModelAvailabilityStatus {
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
  providers: { id: string; name: string; checkedAt: IsoDateTime | null; error: string | null }[]
}

export type PriceMode = 'List' | 'Unlisted' | 'Manual'

export interface CreateModelRequest {
  providerId: string
  name: string
  upstreamModel: string
  kind: ModelKind
  parameterProfile: ParameterProfile
  contextWindow?: number | null
  /** Null or omitted = not known: a PUT replaces it, like contextWindow. */
  maxOutputTokens?: number | null
  isEnabled: boolean
  features?: string[]
  price?: NewPrice
  /** Optional, defaults to true: the price follows the models.dev list price when the model is listed. */
  autoUpdatePrice?: boolean
  description?: string | null
  baseModel?: string | null
  /** Null or omitted = the provider's. */
  residency?: DataResidency | null
  publisher?: string | null
  /** Only for a reranker of an Azure AI Foundry provider, on the provider's resource. */
  requestBaseUrl?: string | null
  requestAuthMode?: ProviderAuthMode | null
  /** The admin's retirement date, yyyy-mm-dd. */
  retiresOn?: string
  /** The retirement date discovery found; the nightly check then keeps it up to date. */
  providerRetiresOn?: string | null
  /** The admin accepts that another provider has the name; without it the server answers 409 (SharedNameProblem). */
  confirmSharedName?: boolean
}

export interface UpdateModelRequest {
  name: string
  upstreamModel: string
  kind: ModelKind
  parameterProfile: ParameterProfile
  contextWindow?: number | null
  /** Null or omitted = not known: a PUT replaces it, like contextWindow. */
  maxOutputTokens?: number | null
  isEnabled: boolean
  features?: string[]
  /** Optional; omitted keeps it. */
  autoUpdatePrice?: boolean
  /** Optional; omitted keeps it, "" removes it. */
  description?: string | null
  /** Optional; omitted keeps it, "" removes it. */
  baseModel?: string | null
  /** Null or omitted = the provider's: a PUT replaces it, so send the model's residencyOverride to keep it. */
  residency?: DataResidency | null
  /** Optional; omitted keeps it, "" removes it. */
  publisher?: string | null
  /** Optional; omitted keeps it, "" removes it (the address derived from the publisher is used). */
  requestBaseUrl?: string | null
  /** Null or omitted = as the provider does: a PUT replaces it, so send the model's requestAuthMode to keep it. */
  requestAuthMode?: ProviderAuthMode | null
  /** The admin's retirement date, yyyy-mm-dd. Optional; omitted keeps it, "" removes it (the provider's applies). */
  retiresOn?: string
  /** As for a new model, when the name changes. */
  confirmSharedName?: boolean
}

/** Why a route target, or a name a routing rule uses, gets no answer. */
export type TargetProblem = 'ModelDisabled' | 'ProviderDisabled' | 'ProviderDrained' | 'NotListed' | 'RouteDisabled' | 'RouteWithoutTarget'

export interface RouteTarget {
  modelId: string
  modelName: string
  providerName: string
  residency: DataResidency
  priority: number
  weight: number
  /** Why the target gets no requests or no answer now; null when it works. */
  problem?: TargetProblem | null
}

export interface Route {
  id: string
  name: string
  description: string | null
  kind: ModelKind
  isEnabled: boolean
  targets: RouteTarget[]
}

export interface RouteTargetRequest {
  modelId: string
  priority: number
  weight: number
}

export interface RouteRequest {
  name: string
  description?: string | null
  kind: ModelKind
  isEnabled: boolean
  targets: RouteTargetRequest[]
}

// ---------- Budgets & alerts ----------
export interface Budget {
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
  /** Omitted by older servers = Usd. Token quotas use limitTokens/spentTokens; their USD fields are 0. */
  unit?: BudgetUnit
  limitTokens?: number
  spentTokens?: number
  /** Token quotas only: counts only requests served by providers of this residency; null = all. */
  residency?: DataResidency | null
}

export interface BudgetRequest {
  scope: BudgetScope
  scopeId: string
  limitUsd: number
  period: BudgetPeriod
  alertThresholds: number[]
  isActive: boolean
  /** Omitted = Usd. */
  unit?: BudgetUnit
  limitTokens?: number
  residency?: DataResidency | null
}

export interface BudgetFilter {
  scope?: BudgetScope
  scopeId?: string
}

export interface BudgetAlert {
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
  spentTokens?: number | null
  limitTokens?: number | null
}

// ---------- Needs attention ----------
export type AttentionSeverity = 'Notice' | 'Warning' | 'Critical'
export type AttentionKind =
  | 'CredentialRejected' | 'OutOfCredit' | 'CircuitOpen' | 'ModelsUnlisted' | 'RouteFails' | 'RuleFails' | 'BudgetAlert' | 'KeyExpiring' | 'ModelRetiring'
  | 'RuleIgnored' | 'RuleMissesModel' | 'RuleNeedsOwner' | 'ModelsUnpriced'

/** One thing to fix; `kind` says what `id` is and which of the other properties are set (utils/attention.ts writes the text). */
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
  alert: BudgetAlert | null
}

/** The connection the admin API saw for the settings request; helps find the reverse proxy's address. */
export interface ObservedConnection {
  remoteAddress: string | null
  forwardedFor: string | null
}

export interface NetworkSettings {
  /** Reverse proxies whose X-Forwarded-For the gateway believes. Empty = the header is ignored. */
  trustedProxies: string[]
  updatedAt: IsoDateTime | null
  observed: ObservedConnection
}

/** Whether the gateways log every request (normally only refused, failed and cancelled ones). */
/** The newest published release on GitHub (drafts and pre-releases excluded). */
export interface LatestRelease {
  version: string
  name: string
  /** The release page on github.com. */
  url: string
  publishedAt: IsoDateTime | null
}

/** The daily price-list check. lastRunAt, updated and error describe the last run of the admin API instance that answered. */
export interface ModelPriceSync {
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
  gdmCatalogUrl?: string | null
  gdmCatalogLoadedAt?: IsoDateTime | null
  gdmCatalogError?: string | null
  gdmSekPerUsd?: number | null
  /** Riksbanken's SEK/USD rate for GDM providers that use it; null when Admin:RiksbankRateUrl is empty. */
  riksbankRateUrl?: string | null
  riksbankSekPerUsd?: number | null
  /** The banking day of the rate, yyyy-mm-dd. */
  riksbankRateDate?: string | null
  riksbankRateError?: string | null
}

export interface VersionInfo {
  /** The running admin API's version, for example 0.6.1 (0.0.0-local for a local build). */
  version: string
  /** Built locally, not from a release tag: never reported as out of date. */
  developmentBuild: boolean
  /** False when Admin:CheckForReleases is off. */
  checkEnabled: boolean
  /** Null before the first successful check, when the check is off, or when there are no releases. */
  latest: LatestRelease | null
  updateAvailable: boolean
  checkedAt: IsoDateTime | null
  /** The last check failed; latest is then what an earlier check found, if anything. */
  checkFailed: boolean
}

/** `GET /api/settings/alerts`: the gateway's alert webhook, never its address. */
export interface AlertSettings {
  /** null: the gateway could not be asked. */
  configured: boolean | null
  format: 'Json' | 'Teams' | 'Slack' | null
}

/** `POST /api/settings/alerts/test`. */
export interface AlertTest {
  delivered: boolean
  /** The receiver's status code; null when it did not answer. */
  statusCode: number | null
}

export interface RequestLogSettings {
  /** Logging every request is on right now. */
  active: boolean
  /** When it switches itself off; null while active = no time limit. */
  until: IsoDateTime | null
  updatedAt: IsoDateTime | null
}

/** `GET /api/usage/missing-costs`: from is never before the oldest kept usage record. */
export interface MissingCosts {
  from: IsoDateTime
  to: IsoDateTime
  models: MissingCostModel[]
}

export interface MissingCostModel {
  modelId: string
  model: string
  providerName: string
  requests: number
  /** Of these, how many came before the model had any price (they get its first one). */
  beforeFirstPrice: number
  costUsd: number
}

export interface MissingCostsFilled {
  requests: number
  costUsd: number
  /** The call stopped at its limit: the same call again goes on. */
  more: boolean
}

export interface RetentionSettings {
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
}

// ---------- Usage ----------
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

export interface UsageSummary {
  from: IsoDateTime
  to: IsoDateTime
  totalCostUsd: number
  totalRequests: number
  totalInputTokens: number
  totalOutputTokens: number
  totalErrors: number
  rows: UsageSummaryRow[]
  /** Set when the period reaches before the oldest kept record: usage before it comes from whole-month totals. */
  monthlyTotalsBefore?: IsoDateTime | null
}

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
  outcome?: RequestOutcome
  /** Only requests that did not succeed. */
  errors?: boolean
  page?: number
  pageSize?: number
}

export interface UsageRequest {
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
  piiActionApplied: string | null
  piiCategories: string[] | string | null
  /** What the content guard flagged, e.g. request:prompt_injection or answer:S1 (categories only). */
  guardFlags?: string | null
  errorCode: string | null
  /** The routing rule that decided where the request went (the last one when rules were chained); null when none applied. */
  routingRuleId: string | null
  routingRuleName: string | null
  costUsd: number
  /** Time spent waiting on providers (failed fallback attempts included); null when no provider was called. */
  upstreamMs: number | null
  /** Streamed answers: time until the first event reached the client. */
  timeToFirstTokenMs: number | null
  /** Streamed answers: from sending the request to the provider that answered until its first event (no fallbacks, no gateway time). */
  providerFirstTokenMs: number | null
  /** The integration's credential key that made the request as this key (x-fors-on-behalf-of); null when the key was used itself. */
  viaKeyId?: string | null
  /** The client's opaque run id and step (x-fors-run-id, x-fors-step). */
  runId?: string | null
  step?: string | null
  /** Parts of the input and output tokens (0 on requests from before they were stored), and pictures generated. */
  cacheWriteInputTokens?: number
  reasoningTokens?: number
  audioInputTokens?: number
  audioOutputTokens?: number
  images?: number
}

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
] as const
export type GatewayEndpointName = (typeof GATEWAY_ENDPOINTS)[number]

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
  outcome?: RequestOutcome
  /** Everything that did not succeed. */
  errors?: boolean
  endpoint?: GatewayEndpointName
}

/** Milliseconds; null when no request in the bucket had the timing. */
export interface LatencyStats {
  avg: number | null
  p50: number | null
  p90: number | null
  p95: number | null
  p99: number | null
}

export interface UsageMetricsTotals {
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
  latency: LatencyStats
  /** The gateway's own time: latency minus time spent waiting on providers. */
  overhead: LatencyStats
  firstToken: { avg: number | null; p50: number | null; p95: number | null }
  /** Output tokens per second of provider time. */
  tokensPerSecond: number | null
}

export interface UsageMetricsBucket {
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
  latency: LatencyStats
  overhead: LatencyStats
  firstTokenAvgMs: number | null
  firstTokenP95Ms: number | null
  tokensPerSecond: number | null
}

export interface UsageModelSeries {
  /** Null for all other models together. */
  model: string | null
  requests: number
  costUsd: number
  requestsPerBucket: number[]
  costUsdPerBucket: number[]
}

export interface UsageMetrics {
  from: IsoDateTime
  to: IsoDateTime
  bucket: 'hour' | 'day'
  timeZone: string
  /** Set when the period reaches back before the oldest kept usage record; the figures start there. */
  recordsFrom: IsoDateTime | null
  totals: UsageMetricsTotals
  buckets: UsageMetricsBucket[]
  models: UsageModelSeries[]
}

export interface Paged<T> {
  items: T[]
  total: number
}

// ---------- PII incidents ----------
export const PII_CATEGORIES = ['Personnummer', 'Samordningsnummer', 'Email', 'Phone', 'Iban'] as const
export type PiiCategory = (typeof PII_CATEGORIES)[number]
/** The policies that can be applied to a request with PII (a key with `Off` is never scanned). */
export type PiiAction = Exclude<PiiPolicy, 'Off'>

export interface PiiIncidentsQuery {
  from?: string
  to?: string
  keyId?: string
  teamId?: string
  departmentId?: string
  category?: PiiCategory
  action?: PiiAction
  page?: number
  pageSize?: number
}

export interface PiiFinding {
  category: PiiCategory
  count: number
}

export interface PiiIncident {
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
  action: PiiAction
  categories: PiiFinding[]
  outcome: RequestOutcome
  statusCode: number
  routingRuleName: string | null
}

/** One page of incidents (all filters) plus counts per category and action (period, department, team and key filters only). */
export interface PiiIncidentReport extends Paged<PiiIncident> {
  from: IsoDateTime
  to: IsoDateTime
  totalIncidents: number
  categories: { category: PiiCategory; requests: number; occurrences: number }[]
  actions: { action: PiiAction; requests: number }[]
}

// ---------- Catalogue ----------
export interface CatalogRoute {
  name: string
  description: string | null
  kind: ModelKind
  residencies: DataResidency[]
  capabilities: ProviderCapability[]
  inputUsdPerMillion: number | null
  outputUsdPerMillion: number | null
}

export interface CatalogModel {
  name: string
  kind: ModelKind
  residency: DataResidency
  capabilities: ProviderCapability[]
  inputUsdPerMillion: number | null
  outputUsdPerMillion: number | null
  description: string | null
  features: string[] | null
}

export interface Catalog {
  gatewayBaseUrl: string
  routes: CatalogRoute[]
  models: CatalogModel[]
}

// ---------- Operations ----------
export interface HealthComponent {
  name: string
  status: HealthStatus
  description: string | null
}

export interface OpsProviderHealth {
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

export type StatsBucket = 'Hour' | 'Day'

export interface ProviderStatsQuery {
  from?: IsoDateTime
  to?: IsoDateTime
  bucket?: 'hour' | 'day'
}

/** Why attempts at a provider failed. */
export type ProviderFailureCause =
  | 'CredentialRejected' | 'OutOfCredit' | 'AccessDenied' | 'ModelNotFound' | 'RateLimited' | 'Timeout' | 'ConnectionFailed'
  | 'ServerError' | 'InvalidAnswer' | 'Misconfigured' | 'EndpointNotSupported' | 'RequestRejected'

export interface ProviderRank {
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
  causes: { cause: ProviderFailureCause; count: number }[]
}

export interface ProviderBucket {
  providerId: string
  start: IsoDateTime
  requests: number
  providerErrors: number
  errorRate: number
  fallbacks: number
  p50FirstTokenMs: number | null
  p95FirstTokenMs: number | null
}

export interface ProviderStability {
  from: IsoDateTime
  to: IsoDateTime
  bucket: StatsBucket
  timeZone: string
  /** Most stable first. */
  providers: ProviderRank[]
  /** Only buckets with traffic. */
  buckets: ProviderBucket[]
}

export interface OpsHealth {
  checkedAt: IsoDateTime
  components: HealthComponent[]
  versions: { adminApi: string; gateway: string | null; schema: string }
  usageWriter: { queueDepth: number; capacity: number; inFlightRecords: number; lastWriteAt: IsoDateTime | null; consecutiveFailures: number } | null
  providers: OpsProviderHealth[]
}

export interface CircuitRequest {
  state: CircuitState
}

/** Config export document – treated as opaque JSON by the UI. */
export type ConfigDocument = Record<string, unknown>

export interface ConfigImportResult {
  created: number
  updated: number
  skipped: number
}

export interface AuditEntry {
  id: string
  timestamp: IsoDateTime
  actor: string
  action: string
  entityType: string
  entityId: string | null
  details: string | Record<string, unknown> | null
  /** Who and from where, as recorded with the entry (older entries have none of these). */
  actorName?: string | null
  actorRoles?: string | null
  actorDepartments?: string | null
  sourceAddress?: string | null
  sessionId?: string | null
  requestId?: string | null
  userAgent?: string | null
}

export interface AuditQuery {
  page?: number
  pageSize?: number
  entityType?: string
  /** Who made the entries: the sign-in subject, or part of the recorded name or e-mail. */
  actor?: string
}

// ---------- Routing rules ----------
/** In evaluation order: the most specific scope is checked first. */
export const ROUTING_SCOPES = ['VirtualKey', 'Team', 'Department', 'Global'] as const
export type RoutingScope = (typeof ROUTING_SCOPES)[number]

/** What to do with a team's or department's routing rules when it is deleted. */
export const ROUTING_RULES_CHOICES = ['delete', 'deactivate'] as const
export type RoutingRulesChoice = (typeof ROUTING_RULES_CHOICES)[number]

export interface RuleTarget {
  /** A route alias or model name. */
  model: string
  weight: number
}

/** Why the gateway ignores an enabled rule (position/length are set for condition errors). */
export interface RuleProblem {
  message: string
  position: number | null
  length: number | null
}

/** A key, team or department a rule applies to; `name` is null when it no longer exists. */
export interface RuleOwner {
  id: string
  name: string | null
}

export interface RoutingRule {
  id: string
  /** The rule's title. */
  name: string
  description: string | null
  isEnabled: boolean
  /** A shipped example rule, off until someone adopts it. Editing or enabling it makes it an ordinary rule. */
  isTemplate: boolean
  /** Lower is checked first within a scope. */
  priority: number
  scope: RoutingScope
  /** The keys, teams or departments (of the scope's kind) the rule is shared by; empty for global rules. */
  scopeIds: string[]
  owners: RuleOwner[]
  /** None of the rule's keys/teams/departments exists any more: the rule never applies until it is reassigned. */
  isOrphaned: boolean
  condition: string
  chain: boolean
  targets: RuleTarget[]
  fallbacks: string[]
  /** Targets or fallbacks that do not exist; the rule cannot be enabled until they do. */
  missingModels: string[]
  validationErrors: RuleProblem[]
  /** Targets or fallbacks that exist but get no answer now. */
  unavailableModels: { model: string; problem: TargetProblem }[]
  createdAt: IsoDateTime
  updatedAt: IsoDateTime
}

export interface RoutingRuleRequest {
  name: string
  description?: string | null
  scope: RoutingScope
  scopeIds: string[]
  isEnabled: boolean
  priority: number
  condition?: string | null
  chain: boolean
  targets: RuleTarget[]
  fallbacks: string[]
}

export interface RoutingRuleFilter {
  scope?: RoutingScope
  scopeId?: string
  orphaned?: boolean
}

export interface RoutingRuleReassignRequest {
  scope: RoutingScope
  scopeIds: string[]
  /** Enable the rule again (default). */
  enable: boolean
}

export interface RoutingRuleReorderRequest {
  scope: RoutingScope
  /** Rule ids in the order they should be checked. */
  ruleIds: string[]
}

export interface ConditionError {
  position: number
  length: number
  message: string
}

export interface ConditionCheck {
  valid: boolean
  errors: ConditionError[]
  /** Variables the condition uses. */
  variables: string[]
  /** Every variable a condition may use. */
  available: { name: string; type: string }[]
}

export interface RoutingRuleTestRequest {
  model: string
  endpoint?: string
  headers?: Record<string, string>
  params?: Record<string, string | number | boolean>
  keyId?: string
  teamId?: string
  departmentId?: string
  budgetUsed?: number
  tokensUsed?: number
  piiDetected?: boolean
  promptTokens?: number
  /** An unsaved rule, tested as if it were saved. */
  draft?: RoutingRuleRequest
  /** The saved rule the draft replaces. */
  draftId?: string
}

export type RuleOutcome = 'Matched' | 'NotMatched' | 'Skipped'

export interface RuleTraceEntry {
  text: string
  leftValue: string | null
  /** null = the comparison could not be evaluated (for example a header that was not sent). */
  result: boolean | null
}

export interface RuleEvaluation {
  ruleId: string
  name: string
  scope: RoutingScope
  priority: number
  chainStep: number
  model: string
  outcome: RuleOutcome
  trace: RuleTraceEntry[]
}

export interface RoutingRuleTestResult {
  matched: boolean
  primaryModel: string | null
  models: { name: string; exists: boolean; type: 'alias' | 'deployment' | 'unknown'; kind: ModelKind | null; enabled: boolean }[]
  applied: { ruleId: string; name: string; fromModel: string; toModel: string }[]
  chainLimitReached: boolean
  evaluation: RuleEvaluation[]
  ignoredRules: { ruleId: string; ruleName: string; message: string; position: number | null; length: number | null }[]
  note: string
}

/** The 409 problem returned when deleting a team/department that still has routing rules and no choice was given. */
export interface ScopedRulesProblem extends ProblemDetails {
  code: 'routing_rules_scoped'
  choices: RoutingRulesChoice[]
  rules: { id: string; name: string; isEnabled: boolean }[]
}

/** A route or routing rule that uses a model (GET /api/models/{id}/impact). */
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

export interface ImpactKey {
  id: string
  name: string
  team: string
  /** The key allows nothing else that exists. */
  onlyThese: boolean
}

/** What uses a model, or all models of a provider. */
export interface Impact {
  routes: ImpactUse[]
  routingRules: ImpactUse[]
  /** At most 50, those left without a model first; keyCount counts all. */
  keys: ImpactKey[]
  keyCount: number
  requests7d: number
}

/** The 409 problem returned when routes or routing rules still use what is being changed. */
export interface InUseProblem extends ProblemDetails {
  code: 'in_use'
  routes: { id: string; name: string }[]
  routingRules: { id: string; name: string }[]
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

export interface DiscoveredModel {
  id: string
  displayName: string
  kind: ModelKind
  parameterProfile: ParameterProfile
  contextWindow: number | null
  features: string[]
  price: DiscoveredPrice | null
  alreadyAdded: boolean
  /** Where a suggested price came from, e.g. the Azure list price meters of a Foundry deployment. */
  priceSource: string | null
  /** From models.dev when the provider has a list. */
  description: string | null
  /** The model behind an Azure deployment. */
  baseModel: string | null
  /** The publisher of a Foundry deployment's model (Cohere). */
  publisher: string | null
  /** Where the deployment processes data, suggested from its deployment type; null = the provider's. */
  residency: DataResidency | null
  /** The model name sent to the provider when it differs from id (GDM docling-advanced is sent as docling). */
  upstreamModel?: string | null
  /** The day the provider retires the model, yyyy-mm-dd; null when it publishes none. */
  retiresOn?: string | null
}

export interface DiscoveredPrice {
  inputPerMillionUsd: number
  cachedInputPerMillionUsd: number
  outputPerMillionUsd: number
  perImageUsd?: number
  audioInputPerMillionUsd?: number
  audioOutputPerMillionUsd?: number
  cacheWriteInputPerMillionUsd?: number | null
  audioPerMinuteUsd?: number
  perPageUsd?: number
  perMegapixelUsd?: number
}
