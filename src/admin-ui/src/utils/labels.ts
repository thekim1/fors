import type {
  AttachmentPolicy,
  IntegrationRole,
  BudgetPeriod,
  ContentGuardPolicy,
  BudgetScope,
  CircuitState,
  DataPermission,
  DataResidency,
  EmailFailure,
  EmailSecurity,
  GatewayEndpointName,
  HealthStatus,
  KeyStatus,
  ModelKind,
  NotificationTopic,
  PiiAction,
  PiiCategory,
  PiiFilterMode,
  PiiHint,
  PiiPolicy,
  PriceMode,
  ProviderCapability,
  ProviderFailureCause,
  ProviderStatus,
  RequestOutcome,
  Role,
  RoutingScope,
  SignInValueSource,
  TargetProblem,
  AUDIT_ENTITIES,
} from '@/api/types'
import { formatNumber } from './format'

export type Tone = 'ok' | 'warn' | 'danger' | 'neutral' | 'accent'

/** What an audit entry is about, as the console calls it. */
export const AUDIT_ENTITY_LABEL: Record<(typeof AUDIT_ENTITIES)[number], string> = {
  Department: 'Department', Team: 'Team', VirtualKey: 'Key', Integration: 'Integration', DataApiKey: 'Data API key', Provider: 'Provider', Model: 'Model',
  Route: 'Route', RoutingRule: 'Routing rule', Budget: 'Budget', Alert: 'Budget alert', Settings: 'Settings', Config: 'Configuration', Keys: 'All keys', Usage: 'Usage',
}

export const KEY_STATUS: Record<KeyStatus, { label: string; tone: Tone }> = {
  Active: { label: 'Active', tone: 'ok' },
  InGracePeriod: { label: 'Grace period', tone: 'warn' },
  Expired: { label: 'Expired', tone: 'neutral' },
  Revoked: { label: 'Revoked', tone: 'danger' },
  Disabled: { label: 'Disabled', tone: 'neutral' },
}

/** What each Data API permission gives access to (docs/data-access.md). */
export const DATA_PERMISSION: Record<DataPermission, { label: string; description: string }> = {
  'usage.aggregate': {
    label: 'Usage totals',
    description: 'Totals per day or month by department, model, provider and residency. No key or team rows; small departments are grouped. For management reporting.',
  },
  'usage.detail': {
    label: 'Usage records',
    description: 'One row per request with key, team, department, model, tokens, cost, latency and outcome. For BI and chargeback.',
  },
  'security.read': {
    label: 'Security data',
    description: 'Refused keys, requests with a PII action or policy refusal, the admin audit log and every key’s status. For the security team’s SIEM.',
  },
  'catalog.read': {
    label: 'Catalogue',
    description: 'Departments, teams, keys (name and prefix only), providers, models, prices and budgets, for joining the other data.',
  },
}

export const HEALTH_STATUS: Record<HealthStatus, { label: string; tone: Tone }> = {
  Healthy: { label: 'Healthy', tone: 'ok' },
  Degraded: { label: 'Degraded', tone: 'warn' },
  Unhealthy: { label: 'Down', tone: 'danger' },
}

/** The provider status computed by the admin API (`GET /api/ops/health`). */
export const PROVIDER_STATUS: Record<ProviderStatus, { label: string; tone: Tone }> = {
  Healthy: { label: 'Healthy', tone: 'ok' },
  Degraded: { label: 'Degraded', tone: 'warn' },
  Unhealthy: { label: 'Down', tone: 'danger' },
  CircuitOpen: { label: 'Circuit open', tone: 'danger' },
  NoRecentTraffic: { label: 'No recent traffic', tone: 'neutral' },
  Disabled: { label: 'Disabled', tone: 'neutral' },
}

export const FAILURE_CAUSE_LABEL: Record<ProviderFailureCause, string> = {
  CredentialRejected: 'Credential rejected',
  OutOfCredit: 'Out of credit',
  AccessDenied: 'Access denied',
  ModelNotFound: 'Model not found',
  RateLimited: 'Rate limited',
  Timeout: 'Timeout',
  ConnectionFailed: 'No connection',
  ServerError: 'Server error',
  InvalidAnswer: 'Unreadable answer',
  Misconfigured: 'Not sent (configuration)',
  EndpointNotSupported: 'Endpoint not supported',
  RequestRejected: 'Request rejected',
}

export const CIRCUIT_LABEL: Record<CircuitState, { label: string; tone: Tone }> = {
  Closed: { label: 'Healthy', tone: 'ok' },
  Open: { label: 'Circuit open', tone: 'danger' },
}

export const RESIDENCY: Record<DataResidency, { label: string; glyph: string; cls: string; description: string }> = {
  OnPrem: { label: 'On-prem', glyph: '■', cls: 'text-res-onprem', description: 'Runs in the municipality’s own data centre.' },
  Eu: { label: 'EU', glyph: '●', cls: 'text-res-eu', description: 'Hosted by a provider inside the EU/EEA.' },
  External: { label: 'External', glyph: '◆', cls: 'text-res-ext', description: 'Hosted outside the EU/EEA.' },
}

export const PII_LABEL: Record<PiiPolicy, string> = {
  Off: 'Off',
  Allow: 'Allow',
  Redact: 'Redact',
  Block: 'Block',
  RerouteToOnPrem: 'On-prem',
}

export const PII_CATEGORY_LABEL: Record<PiiCategory, string> = {
  Personnummer: 'Personal identity number',
  Samordningsnummer: 'Coordination number',
  Email: 'Email address',
  Phone: 'Phone number',
  Iban: 'IBAN',
}

/** Facts about what was found that help tell a false positive. A fixed list: the values are never stored. */
export const PII_HINT_LABEL: Record<PiiHint, string> = {
  CheckDigitRight: 'Check digit right',
  CheckDigitWrong: 'Check digit wrong',
  Labelled: 'Called a personal identity number in the text',
  MaybeTimestamp: 'Could be a date and time',
  NoSuchDate: 'No such birth date',
  MobileNumber: 'Mobile number',
  LandlineNumber: 'Landline number',
  PhoneDigitsOnly: 'Phone number written as digits only',
  SharedMailbox: 'Shared mailbox, such as info@',
  TestOrInternalAddress: 'Test or internal email address',
  InToolData: 'In tool call input or metadata',
  CheckTimedOut: 'A text took too long to check, so all of it counted',
}

/** A category as it is shown: a built-in one by its label, an administrator's filter by its own name. */
export const piiCategoryLabel = (category: string): string => PII_CATEGORY_LABEL[category as PiiCategory] ?? category

export const PII_FILTER_MODE_LABEL: Record<PiiFilterMode, string> = {
  RecordOnly: 'Record only',
  Detect: 'Follow the key’s PII policy',
}

/** What happened to a request with PII, by the key's policy. */
export const PII_ACTION_LABEL: Record<PiiAction, { label: string; tone: Tone }> = {
  Allow: { label: 'Detected, sent on', tone: 'neutral' },
  Redact: { label: 'Redacted', tone: 'ok' },
  Block: { label: 'Blocked', tone: 'warn' },
  RerouteToOnPrem: { label: 'Sent on-prem', tone: 'ok' },
}

export const PII_HINT: Record<PiiPolicy, string> = {
  Off: 'No PII check. Use only for public data.',
  Allow: 'PII is detected and logged as a category, then sent on.',
  Redact: 'Detected PII is masked before it leaves the gateway.',
  Block: 'Requests containing PII are rejected with pii_blocked.',
  RerouteToOnPrem: 'Requests with PII are sent to on-prem models only.',
}

export const CONTENT_GUARD_LABEL: Record<ContentGuardPolicy, string> = { Off: 'Off', Record: 'Record', Block: 'Block' }

export const CONTENT_GUARD_HINT: Record<ContentGuardPolicy, string> = {
  Off: 'No content check.',
  Record: 'Prompt-injection rules and the on-prem guard model check requests; findings are recorded, requests sent on.',
  Block: 'Requests the content guard flags are refused with content_blocked.',
}

export const ATTACHMENT_LABEL: Record<AttachmentPolicy, string> = {
  Allowed: 'All files',
  ImagesOnly: 'Images only',
  None: 'Text only',
}

export const ATTACHMENT_HINT: Record<AttachmentPolicy, string> = {
  Allowed: 'Images, documents, audio and video are sent on. The PII check cannot read file contents.',
  ImagesOnly: 'Images are sent on; documents, audio, video and file references are rejected with attachment_not_allowed.',
  None: 'Any attached file is rejected with attachment_not_allowed. Use for keys handling sensitive data.',
}

/** Shown with a restrictive attachment policy: the check stops files, not text a client extracted from a file. */
export const ATTACHMENT_LIMIT_NOTE =
  'A safeguard, not a guarantee: some chat apps read a file themselves and paste its text into the message. That text is no longer a file, so it gets through. The PII policy still checks it.'

/** Key settings that let requests send the conversation beyond the provider (tool_not_allowed / storage_not_allowed when off). */
export const PROVIDER_TOOLS_HINT =
  'Web search, file search, code interpreter, MCP servers and other tools the provider runs itself. They send the conversation to other services or the internet. Off: only function tools.'
export const PROVIDER_STORAGE_HINT =
  'Lets requests ask the provider to keep the conversation (store, background responses, conversations). Off: refused, and Responses API requests are sent with store: false.'

/** The same setting on a key that has it off. */
export const OPTIONAL_MAX_RESIDENCY_HINT =
  'A request may send the x-fors-max-residency header (OnPrem, Eu or External) to narrow the residencies above.'
export const REQUIRE_MAX_RESIDENCY_HINT =
  'Every request must send the x-fors-max-residency header (OnPrem, Eu or External), or it is refused. The header can only narrow the residencies above.'

/** The admin roles and what each gives (docs/identity-and-roles.md, *Access levels*). */
export const ROLE: Record<Role, { label: string; description: string }> = {
  'gateway-admin': { label: 'Gateway admin', description: 'Everything, in every department.' },
  'department-admin': { label: 'Department admin', description: 'Manage teams, keys and budgets in your departments.' },
  viewer: { label: 'Viewer', description: 'Read usage, PII incidents and the catalogue in your departments.' },
  'team-admin': { label: 'Team admin', description: 'Create, change, rotate and revoke the keys of your teams.' },
}

/** A key's part in an integration (docs/integrations.md). */
export const INTEGRATION_ROLE: Record<IntegrationRole, { label: string; description: string }> = {
  None: { label: 'None', description: 'An ordinary key that an application presents itself.' },
  Assigned: {
    label: 'Assigned',
    description:
      'For one chatbot or knowledge base of the integration. It has no secret: the integration uses it by reference, and its usage, limits and budgets are this key’s and this team’s.',
  },
  Credential: {
    label: 'Credential',
    description: 'What the integration’s own services sign in with. Belongs to the integration’s owner team; only gateway admins change it.',
  },
}

export const INTEGRATION_SCOPE: Record<string, { label: string; description: string } | undefined> = {
  'usage.read': { label: 'Read usage', description: 'Usage and budget status of the integration’s own keys (Integration API).' },
  'organisation.read': {
    label: 'Read the organisation',
    description: 'Every department and team in the key’s context (/v1/fors/context), not only those of the integration’s keys.',
  },
}

/** Shown on a key assigned to an integration: one question in the platform is usually several requests on the key. */
export const ASSIGNED_KEY_HINT =
  'The integration may make several requests on this key for one question (for example rewriting the question, searching, ranking and answering). ' +
  'Allow every model it uses for them, embedding and rerank models included, and set requests per minute for that many requests per question.'

/** Shown on a credential key's residencies: they bound the keys it acts as. */
export const CREDENTIAL_RESIDENCY_HINT =
  'Also an upper bound on every key this key is used for: a request made as an assigned key reaches only residencies both keys allow.'

/** A scope's label, or the scope itself for one this console does not know yet. */
export function integrationScopeLabel(scope: string): string {
  return INTEGRATION_SCOPE[scope]?.label ?? scope
}

export const SCOPE_LABEL: Record<BudgetScope, string> = { Department: 'Department', Team: 'Team', VirtualKey: 'Key' }
export const ROUTING_SCOPE_LABEL: Record<RoutingScope, string> = { VirtualKey: 'Key', Team: 'Team', Department: 'Department', Global: 'Global' }
export const ROUTING_SCOPE_PLURAL: Record<RoutingScope, string> = { VirtualKey: 'Keys', Team: 'Teams', Department: 'Departments', Global: 'Everyone' }
export const ROUTING_SCOPE_HEADING: Record<RoutingScope, string> = {
  VirtualKey: 'Key rules',
  Team: 'Team rules',
  Department: 'Department rules',
  Global: 'Global rules',
}
export const ROUTING_SCOPE_HINT: Record<RoutingScope, string> = {
  VirtualKey: 'Apply to the chosen keys (and the keys that replace them when they are rotated).',
  Team: 'Apply to every key in the chosen teams.',
  Department: 'Apply to every key in the chosen departments.',
  Global: 'Apply to every request.',
}
export const PERIOD_LABEL: Record<BudgetPeriod, string> = {
  Hourly: 'Hourly',
  Daily: 'Daily',
  Weekly: 'Weekly',
  Monthly: 'Monthly',
  Quarterly: 'Quarterly',
  Yearly: 'Yearly',
}
/** Where a model's price comes from (Model.priceMode). */
export const PRICE_MODE_LABEL: Record<PriceMode, string> = {
  List: 'Price list',
  Unlisted: 'Set by hand (not in price list)',
  Manual: 'Set by hand',
}

export const KIND_LABEL: Record<ModelKind, string> = {
  Chat: 'Chat',
  Embedding: 'Embedding',
  Transcription: 'Speech to text',
  Realtime: 'Realtime (live)',
  SpeechTranslation: 'Live interpreting',
  Image: 'Image generation',
  Rerank: 'Rerank',
  SpeechSynthesis: 'Text to speech',
  DocumentConversion: 'Document conversion',
  Decision: 'Decision (SystemOne)',
  Forecast: 'Forecast',
}

export const PROVIDER_TYPE_LABEL: Record<import('@/api/types').ProviderType, string> = {
  OpenAI: 'OpenAI',
  AzureOpenAI: 'Azure OpenAI',
  AzureAIFoundry: 'Azure AI Foundry',
  Anthropic: 'Anthropic',
  Ollama: 'Ollama',
  OllamaCloud: 'Ollama Cloud',
  OpenAICompatible: 'OpenAI-compatible',
  Gdm: 'GDM AI',
  Gemini: 'Gemini API',
  VertexAI: 'Google Vertex AI',
  AmazonBedrock: 'Amazon Bedrock',
}

/**
 * What each provider type serves (ProviderTypes.cs in the domain; keep the two in step). Null: an OpenAI-compatible server,
 * where the admin chooses the endpoints.
 */
export const TYPE_CAPABILITIES: Record<import('@/api/types').ProviderType, import('@/api/types').ProviderCapability[] | null> = {
  OpenAI: ['ChatCompletions', 'Streaming', 'Embeddings', 'Responses', 'AudioTranscriptions', 'AudioTranslations', 'Realtime', 'Images'],
  AzureOpenAI: ['ChatCompletions', 'Streaming', 'Embeddings', 'Responses', 'AudioTranscriptions', 'AudioTranslations', 'Realtime', 'Images'],
  AzureAIFoundry: ['ChatCompletions', 'Streaming', 'Embeddings', 'Responses', 'AudioTranscriptions', 'AudioTranslations', 'Realtime', 'Images'],
  Anthropic: ['ChatCompletions', 'Streaming', 'AnthropicMessages'],
  Ollama: ['ChatCompletions', 'Streaming', 'Embeddings'],
  OllamaCloud: ['ChatCompletions', 'Streaming'],
  OpenAICompatible: null,
  Gdm: ['ChatCompletions', 'Streaming', 'Embeddings', 'AudioTranscriptions', 'Images', 'Rerank', 'AudioSpeech', 'DocumentConversion', 'Decision', 'Forecast', 'VllmRealtime'],
  Gemini: ['ChatCompletions', 'Streaming', 'Embeddings', 'Images'],
  VertexAI: ['ChatCompletions', 'Streaming', 'Embeddings', 'AnthropicMessages'],
  AmazonBedrock: ['ChatCompletions', 'Streaming', 'Embeddings', 'Responses', 'AnthropicMessages'],
}

export const AUTH_MODE_LABEL: Record<import('@/api/types').ProviderAuthMode, string> = {
  None: 'No authentication',
  Bearer: 'Bearer token',
  ApiKeyHeader: 'API key header',
  XApiKeyHeader: 'X-API-Key header',
  AwsAccessKey: 'AWS access key',
  GoogleServiceAccount: 'Google service account',
}

/** How a provider of the type can be authenticated, the usual way first (ProviderTypes.AuthModes in the domain; keep the two in step). */
export const authModesOf = (type: import('@/api/types').ProviderType): readonly import('@/api/types').ProviderAuthMode[] =>
  type === 'AmazonBedrock' ? ['Bearer', 'AwsAccessKey']
  : type === 'VertexAI' ? ['GoogleServiceAccount']
  : type === 'Gemini' ? ['Bearer']
  : ['None', 'Bearer', 'ApiKeyHeader', 'XApiKeyHeader']

export const PARAMETER_PROFILE_LABEL: Record<import('@/api/types').ParameterProfile, string> = {
  Standard: 'Standard',
  OpenAIReasoning: 'OpenAI reasoning',
}

export const CAPABILITY_LABEL: Record<ProviderCapability, string> = {
  ChatCompletions: 'Chat completions',
  Embeddings: 'Embeddings',
  Responses: 'Responses',
  AnthropicMessages: 'Anthropic messages',
  Streaming: 'Streaming',
  AudioTranscriptions: 'Speech to text',
  Realtime: 'Live audio (realtime)',
  Images: 'Image generation and editing',
  Rerank: 'Rerank (Cohere-compatible)',
  AudioTranslations: 'Speech to English text',
  AudioSpeech: 'Text to speech',
  DocumentConversion: 'Document conversion',
  Decision: 'Decisions (SystemOne)',
  Forecast: 'Forecast',
  VllmRealtime: 'Live transcription (vLLM)',
}

/** What a list of recipients can be emailed about (Settings > Email notifications). */
export const NOTIFICATION_TOPIC_LABEL: Record<NotificationTopic, { label: string; description: string }> = {
  Providers: { label: 'Providers', description: 'A credential is rejected, an account is out of credit or a circuit is open.' },
  Budgets: { label: 'Budgets', description: 'A budget or token quota passes one of its alert levels.' },
  Routing: { label: 'Routes and routing rules', description: 'One fails, is ignored or needs an owner.' },
  Models: { label: 'Models', description: 'One is no longer offered, or retires within 60 days.' },
  Keys: { label: 'Keys', description: 'One expires within 14 days.' },
  Prices: { label: 'Prices', description: 'A model has no price, so its cost is not counted.' },
}

export const EMAIL_SECURITY_LABEL: Record<EmailSecurity, string> = {
  StartTls: 'STARTTLS (usually port 587)',
  Tls: 'TLS (usually port 465)',
  None: 'None, internal relay only (usually port 25)',
}

/** Why an email was not delivered, and what to do. */
export const EMAIL_FAILURE_TEXT: Record<EmailFailure, string> = {
  ConnectionFailed: 'The mail server could not be reached. Check its address and port, and that the firewall lets the admin API reach it.',
  TimedOut: 'The mail server did not answer in time. Check the port and encryption, and that the firewall lets the admin API reach it.',
  TlsFailed: 'No secure connection could be made. The server may not offer this kind of encryption on this port, or its certificate is not trusted.',
  SignInRefused: 'The mail server refused the user name or password, or does not allow signing in this way.',
  SenderRefused: 'The mail server does not let the sender address send.',
  RecipientsRefused: 'The mail server refused one or more recipients. Check the addresses.',
  MessageRefused: 'The mail server refused the message.',
  PasswordUnreadable: 'The stored password can no longer be read. Enter it again.',
}

/** The website's guides the admin UI links to (site/content.mjs: /docs/<slug>/). */
export const DOCS = {
  alerts: 'https://thekim1.github.io/fors/docs/alerts/',
  integrations: 'https://thekim1.github.io/fors/docs/integrations/',
  dataAccess: 'https://thekim1.github.io/fors/docs/data-access/',
} as const

/** A capability in a chip (layout audit step 10): the Catalogue shows each alias's as short chips, the full name as the title. */
export const CAPABILITY_SHORT: Record<ProviderCapability, string> = {
  ChatCompletions: 'Chat',
  Embeddings: 'Embeddings',
  Responses: 'Responses',
  AnthropicMessages: 'Messages',
  Streaming: 'Streaming',
  AudioTranscriptions: 'Speech to text',
  Realtime: 'Realtime',
  Images: 'Images',
  Rerank: 'Rerank',
  AudioTranslations: 'Speech to English',
  AudioSpeech: 'Text to speech',
  DocumentConversion: 'Documents',
  Decision: 'Decisions',
  Forecast: 'Forecast',
  VllmRealtime: 'Live transcription',
}

export const OUTCOME_LABEL: Record<RequestOutcome, { label: string; tone: Tone }> = {
  Success: { label: 'Success', tone: 'ok' },
  ProviderError: { label: 'Provider error', tone: 'danger' },
  BudgetExceeded: { label: 'Over budget', tone: 'danger' },
  RateLimited: { label: 'Rate limited', tone: 'warn' },
  PiiBlocked: { label: 'PII blocked', tone: 'warn' },
  Rejected: { label: 'Rejected', tone: 'warn' },
  ClientCancelled: { label: 'Cancelled', tone: 'neutral' },
}

/** Where a sign-in value comes from (Settings › Sign-in and the setup wizard). */
export const SIGN_IN_SOURCE: Record<SignInValueSource, { label: string; tone: Tone }> = {
  deployment: { label: 'Set by the deployment', tone: 'accent' },
  wizard: { label: 'Set in setup', tone: 'ok' },
  default: { label: 'Default', tone: 'neutral' },
}

/**
 * Every reason a setup test sign-in can end with, as the admin API names them: the refusals of `POST /bff/setup/test` and the
 * results of its callback. The source is `SetupTestReasons` in src/Fors.AdminApi/Setup/SetupProvider.cs (without
 * `passed`); keep this list equal to it. SETUP_TEST_REASON has a text for each (labels.spec.ts).
 */
export const SETUP_TEST_REASONS = [
  'authority_invalid',
  'authority_unreachable',
  'tls',
  'redirected',
  'not_discovery',
  'issuer_mismatch',
  'insecure_endpoint',
  'par_required',
  'keys_unavailable',
  'stored_secret_unreadable',
  'provider_error',
  'token_refused',
  'token_endpoint_unreachable',
  'id_token_missing',
  'id_token_invalid',
  'nonce_mismatch',
  'secret_required',
  'deployment_secret_without_authority',
  'browser_mismatch',
  'session_expired',
  'unknown_test',
] as const
export type SetupTestReason = (typeof SETUP_TEST_REASONS)[number]

/** Why a test sign-in could not start or failed: the step that failed and what to do. */
export const SETUP_TEST_REASON: Record<SetupTestReason, string> = {
  authority_invalid:
    'The provider address is not valid. Enter the full https address of the provider’s issuer, without a query or #, for example https://login.example.org/realms/fors.',
  authority_unreachable:
    'The admin API could not reach the provider address. Check the address, and that the admin API can reach the provider through the network and any proxy.',
  tls: 'The admin API does not trust the provider’s certificate. Add the provider’s certificate authority to the admin API’s trusted certificates, or check the address.',
  redirected: 'The provider address answered with a redirect, and the admin API follows none. Enter exactly the address the provider names as its issuer.',
  not_discovery:
    'The provider address does not lead to an OpenID Connect discovery document. Check the address: for Keycloak it ends with /realms/ and the realm, for Entra ID with /v2.0.',
  issuer_mismatch: 'The provider names itself with another address (its issuer). Enter exactly the issuer the provider names, including any trailing slash.',
  insecure_endpoint: 'The provider lists an address that is not https, and the admin console signs in over https only. Fix the provider’s public address.',
  par_required:
    'The provider requires pushed authorization requests, which the admin console’s sign-in does not make. Turn that requirement off for this client at the provider.',
  keys_unavailable: 'The admin API could not fetch the provider’s signing keys. Check that the provider publishes its keys and that the admin API can reach them.',
  stored_secret_unreadable: 'The stored client secret can no longer be read (the Data Protection key ring changed). Type the client secret again.',
  provider_error:
    'The provider sent you back with an error instead of signing you in. Check that the redirect URI is registered for this client, that the client is enabled and that you may use it. Then test again.',
  token_refused:
    'The provider refused the sign-in’s code exchange. Most often the client secret or the client ID is wrong, or the client needs a secret and none was given. Check them and test again.',
  token_endpoint_unreachable:
    'The admin API could not reach the provider’s token address. Check that the admin API can reach the provider through the network and any proxy.',
  id_token_missing: 'The provider sent no ID token. Check that the client is an OpenID Connect client that allows the openid scope.',
  id_token_invalid:
    'The provider’s ID token did not pass the checks of its signature, issuer, audience (the client ID) or lifetime. Check the client ID, and that the clocks of the admin API and the provider are right.',
  nonce_mismatch: 'The provider’s answer did not belong to this test. Test again.',
  secret_required:
    'The provider address or the client ID is not the one the stored client secret belongs to, so that secret is not sent. Type the client secret of this client, or choose a public client.',
  deployment_secret_without_authority:
    'The deployment sets the client secret but not the provider address, so that secret is never sent to an address typed here. Remove the client secret from the deployment and type it here instead.',
  browser_mismatch: 'The sign-in finished in another browser than the one that started the test. Test again, and sign in in the window the test opens.',
  session_expired: 'Your setup session ended before the sign-in finished. Enter the setup code again, then test again.',
  unknown_test: 'The test is unknown, already used or expired. Test again.',
}

/** A test reason's text; a code this console does not know gets a generic text that names it. */
export function setupTestReasonText(reason: string | null | undefined): string {
  return (reason && SETUP_TEST_REASON[reason as SetupTestReason]) || `The test sign-in failed (${reason ?? 'no reason given'}). Check the values and test again.`
}

/**
 * The reasons `POST /bff/setup/complete` refuses to save with (`setup_test_required`): `SetupService.CompleteAsync` in
 * src/Fors.AdminApi/Setup/SetupService.cs. Keep this list equal to it.
 */
export const SETUP_COMPLETE_REASONS = ['unknown_test', 'not_latest', 'not_passed', 'not_gateway_admin', 'values_changed'] as const
export type SetupCompleteReason = (typeof SETUP_COMPLETE_REASONS)[number]

export const SETUP_COMPLETE_REASON: Record<SetupCompleteReason, string> = {
  unknown_test: 'This setup session does not know the test. Test sign-in again, then save.',
  not_latest: 'A newer test sign-in was started. Wait for its result, then save.',
  not_passed: 'The latest test sign-in did not pass. Test again.',
  not_gateway_admin:
    'The person who tested does not come out as a gateway admin. Give them the role gateway-admin at the provider, or a group the deployment maps to it, and test again.',
  values_changed: 'The values differ from the ones tested. Test sign-in again with these values.',
}

export function setupCompleteReasonText(reason: string | null | undefined): string {
  return (reason && SETUP_COMPLETE_REASON[reason as SetupCompleteReason]) || `Saving needs a passed test sign-in by a gateway admin (${reason ?? 'no reason given'}). Test sign-in again.`
}

export const TONE_CLASSES: Record<Tone, string> = {
  ok: 'bg-ok-soft text-ok',
  warn: 'bg-warn-soft text-warn',
  danger: 'bg-danger-soft text-danger',
  neutral: 'bg-sunken text-fg-2',
  accent: 'bg-accent-soft text-accent-ink',
}

export function plural(count: number, singular: string, pluralForm = `${singular}s`): string {
  return `${formatNumber(count)} ${count === 1 ? singular : pluralForm}`
}

/** The filter bar's count: "3 of 12 keys" while something is left out, nothing otherwise (the page says the total itself). */
export function matches(shown: number, total: number, singular: string): string {
  return shown === total ? '' : `${formatNumber(shown)} of ${plural(total, singular)}`
}

/** `allowedModels: []` means every model; `allowedResidencies: []` means any residency. */
export function modelsLabel(models: readonly string[]): string {
  return models.length === 0 ? 'All models' : models.join(', ')
}

export function residenciesLabel(residencies: readonly DataResidency[]): string {
  return residencies.length === 0 ? 'Any residency' : residencies.map((r) => RESIDENCY[r].label).join(', ')
}

/** Known model capability tags, in display order. Providers may report others; those are shown as reported. */
export const MODEL_FEATURES = ['tools', 'vision', 'thinking', 'image generation', 'embedding', 'audio', 'code'] as const

export function featureLabel(feature: string): string {
  return feature.charAt(0).toUpperCase() + feature.slice(1)
}

/** Help and its search. `words` find Help itself in Ctrl K. */
export const HELP = {
  title: 'Help',
  description: 'What each page of the console is for, and how to run Fors',
  words: ['handbook', 'documentation', 'manual', 'guide', 'hjälp', 'handbok', 'dokumentation'],
  groups: {
    pages: 'Pages of the console',
    tasks: 'Tasks',
    concepts: 'Concepts',
    troubleshooting: 'Troubleshooting',
    reference: 'Reference',
    operations: 'Install, run and connect',
  },
  sections: 'On this page',
  showSections: (count: number) => `Show ${count} sections`,
  hideSections: 'Hide sections',
  searchLabel: 'Search Help',
  search: 'Search',
  results: 'Search results',
  found: (count: number) => (count === 1 ? '1 section found' : `${count} sections found`),
  noResults: 'Nothing in Help matches. Try other words, in English or Swedish.',
  unavailable: 'This installation has no help pages.',
  unknownPage: 'There is no help page here yet. These are the pages there are:',
  back: 'Back',
  contents: 'All help pages',
  openAsPage: 'Open as page',
  version: (version: string) => `Help for Fors ${version}`,
} as const

// Shared with Källa's admin UI (docs/admin-ui.md, *Shared with Källa*): the components below read these groups, so they
// copy between the two repositories unchanged. Keep the names and keys the same in both.

/** Words more than one shared component uses. */
export const COMMON = {
  cancel: 'Cancel',
  clearFilters: 'Clear filters',
  close: 'Close',
  closeHelp: 'Close help',
  empty: 'Nothing to show yet.',
  help: 'Help',
  loading: 'Loading',
  newTab: '(opens in a new tab)',
  next: 'Next',
  previous: 'Previous',
  retry: 'Try again',
} as const

export const PAGINATION = {
  page: (page: number, count: number) => `Page ${page} of ${count}`,
  range: (first: string, last: string, total: string) => `${first}–${last} of ${total}`,
} as const

/** The shell's own names. */
export const SHELL = {
  /** The breadcrumb above a detail page's title. */
  breadcrumb: 'Breadcrumb',
} as const

/** The save bar and the unsaved-changes guard (layout rule 7). */
export const UNSAVED = {
  region: 'Unsaved changes',
  count: (n: number) => `${n} unsaved ${n === 1 ? 'change' : 'changes'}`,
  save: 'Save changes',
  discard: 'Discard',
  discardTitle: (n: number) => `Discard ${n} unsaved ${n === 1 ? 'change' : 'changes'}?`,
  discardConsequence: 'The form goes back to what is saved.',
  leave: 'You have unsaved changes. Leave without saving them?',
  closeDrawer: (n: number) => `Close without saving ${n} unsaved ${n === 1 ? 'change' : 'changes'}?`,
} as const

/** Said wherever a model without a price can be switched on. */
export const NO_PRICE = 'No price: the cost of its requests is not counted in usage and budgets.'

/** The endpoints a routing rule can name (`endpoint`), as the gateway calls them. */
export const ENDPOINT_OPTIONS = [
  { value: 'chat_completions', label: 'Chat completions' },
  { value: 'embeddings', label: 'Embeddings' },
  { value: 'responses', label: 'Responses' },
  { value: 'anthropic_messages', label: 'Anthropic messages' },
  { value: 'audio_transcriptions', label: 'Audio transcriptions' },
  { value: 'audio_translations', label: 'Audio translations' },
  { value: 'image_generations', label: 'Image generations' },
  { value: 'image_edits', label: 'Image edits' },
  { value: 'realtime', label: 'Realtime (live audio)' },
  { value: 'realtime_translations', label: 'Realtime translations (interpreting)' },
  { value: 'rerank', label: 'Rerank' },
  { value: 'audio_speech', label: 'Text to speech' },
  { value: 'document_conversion', label: 'Document conversion' },
  { value: 'systemone', label: 'Decisions (SystemOne)' },
  { value: 'forecast', label: 'Forecast' },
  { value: 'realtime_gdm', label: 'Live transcription (GDM)' },
]

/** Filter chips and the period picker (layout rule 2). */
export const FILTERS = {
  period: 'Period',
  periods: {
    '24h': 'Last 24 hours', '7d': 'Last 7 days', '30d': 'Last 30 days', '90d': 'Last 90 days', month: 'This month', custom: 'Custom…',
  } as Record<string, string>,
  from: 'From',
  to: 'To',
  /** The button of the custom dates: nothing is read before both are chosen. */
  useDates: 'Use these dates',
  upToNow: 'up to now',
  remove: (filter: string) => `Remove the ${filter.toLowerCase()} filter`,
  change: (filter: string, value: string) => `${filter}: ${value}. Change`,
  clear: 'Clear filters',
  add: 'Add a filter',
  /** What can be filtered, as the empty box says it: "Filter by team, model or key". */
  by: (filters: readonly string[]) => {
    const names = filters.map((f) => f.toLowerCase())
    return `Filter by ${names.length > 1 ? `${names.slice(0, -1).join(', ')} or ${names.at(-1)}` : names.join('')}`
  },
  /** The heading of the list of filters, and of a filter's choices: "Keys · 48", or "Keys · 3 of 48" for a search. */
  list: 'Filter by',
  found: (heading: string, found: number, of: number) => `${heading} · ${found === of ? '' : `${formatNumber(found)} of `}${formatNumber(of)}`,
  search: (heading: string) => `Search ${heading.toLowerCase()}`,
  searchAll: 'Search all filters',
  showAll: (found: number, heading: string, text: string) => `Show all ${formatNumber(found)} ${heading.toLowerCase()} with “${text}”`,
  contains: (filter: string, text: string) => `${filter} contains “${text}”`,
  none: (text: string) => `Nothing is called “${text}”.`,
  type: 'Type what to look for.',
  nothing: 'Nothing to choose from yet.',
  tooMany: (shown: number) => `Only the first ${shown} are shown. Type to find the others.`,
  choices: (n: number) => plural(n, 'choice'),
  chosen: '(chosen)',
  /** The phone's button and its sheet: the title, the way back to all filters, and the button that closes it. */
  title: 'Filters',
  all: 'All filters',
  inUse: 'Filters in use',
  show: (count: string) => (count ? `Show ${count}` : 'Done'),
  noMatches: (what: string) => `No ${what} match these filters`,
  noMatchesHint: 'Take one away, or choose a longer period.',
  showPeriod: (period: string) => `Show the ${period.toLowerCase()}`,
} as const

/** The ⋯ menu of a header or a row (layout rule 1); its name says whose actions they are. */
export const MENU = {
  more: (name: string) => `More actions for ${name}`,
  delete: 'Delete…',
} as const

/** The gateway's endpoints, by name (the Usage dashboard's Endpoint filter). */
export const ENDPOINT_LABEL: Record<GatewayEndpointName, string> = {
  ChatCompletions: 'Chat completions',
  Responses: 'Responses',
  AnthropicMessages: 'Anthropic messages',
  Embeddings: 'Embeddings',
  AudioTranscriptions: 'Audio transcriptions',
  AudioTranslations: 'Audio translations',
  Realtime: 'Live audio',
  RealtimeTranslations: 'Live translation',
  ImageGenerations: 'Image generation',
  ImageEdits: 'Image edits',
  AnthropicCountTokens: 'Token counting',
  Rerank: 'Rerank',
  AudioSpeech: 'Text to speech',
  DocumentConversion: 'Document conversion',
  SystemOne: 'Decisions (SystemOne)',
  Forecast: 'Forecast',
  RealtimeGdm: 'Live transcription (GDM)',
}

/** Why a route target or a rule's model gets no answer, after its name: "gpt-4.1: model disabled". */
export const TARGET_PROBLEM_LABEL: Record<TargetProblem, string> = {
  ModelDisabled: 'Model disabled',
  ProviderDisabled: 'Provider disabled',
  ProviderDrained: 'Provider drained',
  NotListed: 'No longer offered',
  RouteDisabled: 'Route disabled',
  RouteWithoutTarget: 'Route has no working target',
}
