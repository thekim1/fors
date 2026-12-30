import type { AttachmentPolicy, ContentGuardPolicy, DataResidency, Integration, IntegrationRole, PiiPolicy, RequestPolicy, VirtualKey } from '@/api/types'
import { emptyPolicyDraft, toPolicyDraft, type PolicyDraft } from '@/components/policy/policyDraft'
import { addressListError, formatAddressList, parseAddressList } from '@/utils/addresses'
import { ATTACHMENT_LABEL, CONTENT_GUARD_LABEL, PII_LABEL, RESIDENCY, plural } from '@/utils/labels'
import { dateInputToIso, expiryError, isBlank, isoToDateInput, parseInteger } from '@/utils/validation'

/** A key as the form edits it: numbers, dates and addresses as text, and "all models" and "all providers" as answers of their own. */
export interface KeyDraft {
  teamId: string
  name: string
  description: string
  expiresAt: string
  isEnabled: boolean
  allowAll: boolean
  models: string[]
  allProviders: boolean
  providerNames: string[]
  residencies: DataResidency[]
  requireMaxResidency: boolean
  piiPolicy: PiiPolicy
  contentGuardPolicy: ContentGuardPolicy
  attachmentPolicy: AttachmentPolicy
  allowProviderTools: boolean
  allowProviderStorage: boolean
  addresses: string
  requestsPerMinute: string
  tokensPerMinute: string
  maxConcurrentRequests: string
  integrationId: string
  integrationRole: IntegrationRole
  integrationScopes: string[]
  policy: PolicyDraft
}

/** The id of each field's control, in the order they are shown: the first one with an error gets the focus. */
export const KEY_FIELDS = {
  teamId: 'key-team',
  name: 'key-name',
  expiresAt: 'key-expires',
  allowedModels: 'key-models',
  description: 'key-description',
  integrationId: 'key-integration',
  integrationScopes: 'key-integration-scopes',
  allowedResidencies: 'key-residency',
  piiPolicy: 'key-pii',
  attachmentPolicy: 'key-attachments',
  allowedProviders: 'key-providers',
  allowedIpRanges: 'key-addresses',
  requestsPerMinute: 'key-rpm',
  tokensPerMinute: 'key-tpm',
  maxConcurrentRequests: 'key-concurrent',
  requestPolicy: 'key-policy-max-output',
} as const
export type KeyField = keyof typeof KEY_FIELDS
export type KeyErrors = Partial<Record<KeyField, string>>

/** What a new key has unless someone changes it. `changedSettings` names what differs from this. */
const newKey = (): KeyDraft => ({
  teamId: '',
  name: '',
  description: '',
  expiresAt: '',
  isEnabled: true,
  allowAll: true,
  models: [],
  allProviders: true,
  providerNames: [],
  residencies: [],
  requireMaxResidency: false,
  piiPolicy: 'RerouteToOnPrem',
  contentGuardPolicy: 'Off',
  attachmentPolicy: 'Allowed',
  allowProviderTools: false,
  allowProviderStorage: false,
  addresses: '',
  requestsPerMinute: '60',
  tokensPerMinute: '',
  maxConcurrentRequests: '',
  integrationId: '',
  integrationRole: 'Assigned',
  integrationScopes: [],
  policy: emptyPolicyDraft(),
})
const DEFAULT_SETTINGS = 'Default settings: any residency and provider, requests with personal data go on-prem, 60 requests per minute.'

/** A key's settings in the form; without a key, a new one. A copy gets a name of its own. */
export function toKeyDraft(key: VirtualKey | null | undefined, copy = false): KeyDraft {
  const start = newKey()
  if (!key) return start
  return {
    teamId: key.teamId,
    name: copy ? `${key.name} (copy)` : key.name,
    description: key.description ?? '',
    expiresAt: isoToDateInput(key.expiresAt),
    isEnabled: key.isEnabled,
    allowAll: key.allowedModels.length === 0,
    models: [...key.allowedModels],
    allProviders: (key.allowedProviders ?? []).length === 0,
    providerNames: [...(key.allowedProviders ?? [])],
    residencies: [...key.allowedResidencies],
    requireMaxResidency: key.requireMaxResidency ?? start.requireMaxResidency,
    piiPolicy: key.piiPolicy,
    contentGuardPolicy: key.contentGuardPolicy ?? start.contentGuardPolicy,
    attachmentPolicy: key.attachmentPolicy ?? start.attachmentPolicy,
    allowProviderTools: key.allowProviderTools ?? start.allowProviderTools,
    allowProviderStorage: key.allowProviderStorage ?? start.allowProviderStorage,
    addresses: formatAddressList(key.allowedIpRanges),
    requestsPerMinute: key.requestsPerMinute?.toString() ?? '',
    tokensPerMinute: key.tokensPerMinute?.toString() ?? '',
    maxConcurrentRequests: key.maxConcurrentRequests?.toString() ?? '',
    integrationId: key.integrationId ?? '',
    integrationRole: key.integrationRole && key.integrationRole !== 'None' ? key.integrationRole : start.integrationRole,
    integrationScopes: [...(key.integrationScopes ?? [])],
    policy: toPolicyDraft(key.requestPolicy),
  }
}

/** The key's part in an integration (docs/integrations.md), which is chosen when it is created and never changed. */
export function roleOf(draft: KeyDraft, existing: VirtualKey | null | undefined): IntegrationRole {
  if (existing) return existing.integrationRole ?? 'None'
  return draft.integrationId ? draft.integrationRole : 'None'
}

function limitError(value: string, label: string): string | null {
  if (isBlank(value)) return null
  const parsed = parseInteger(value)
  return parsed === null || Number.isNaN(parsed) || parsed < 1 ? `${label} must be a whole number of 1 or more.` : null
}

function teamError(draft: KeyDraft, credentialOf: Integration | null): string | null {
  if (!draft.teamId) return 'Choose the team that owns this key.'
  return credentialOf && draft.teamId !== credentialOf.ownerTeamId
    ? `A credential key belongs to the integration’s owner team (${credentialOf.ownerTeamName ?? 'its team'}).`
    : null
}

interface CheckedAs {
  /** The key exists: its team stays. */
  existing: boolean
  /** The integration a new key is the credential of. */
  credentialOf: Integration | null
  /** The draft's models that the chosen providers serve. */
  chosenModels: string[]
  canPickProviders: boolean
  /** Used through an integration, so without client addresses. */
  assigned: boolean
}

/** What is wrong with the draft, by field; the request policy has its own check (`fromPolicyDraft`). */
export function keyErrors(draft: KeyDraft, { existing, credentialOf, chosenModels, canPickProviders, assigned }: CheckedAs) {
  return {
    teamId: !existing && teamError(draft, credentialOf),
    name: isBlank(draft.name) && 'Give the key a name so people can recognise it.',
    allowedModels: !draft.allowAll && chosenModels.length === 0 && 'Select at least one model, or allow all models.',
    allowedProviders: canPickProviders && !draft.allProviders && draft.providerNames.length === 0 && 'Select at least one provider, or allow all providers.',
    allowedIpRanges: assigned ? '' : addressListError(parseAddressList(draft.addresses)),
    requestsPerMinute: limitError(draft.requestsPerMinute, 'Requests per minute'),
    tokensPerMinute: limitError(draft.tokensPerMinute, 'Tokens per minute'),
    maxConcurrentRequests: limitError(draft.maxConcurrentRequests, 'Requests at once'),
    expiresAt: expiryError(draft.expiresAt),
  } satisfies Partial<Record<KeyField, string | null | false>>
}

/** The settings a valid draft sends both for a new key and a changed one. */
export function fromKeyDraft(draft: KeyDraft, chosenModels: string[], requestPolicy: RequestPolicy) {
  return {
    name: draft.name.trim(),
    description: isBlank(draft.description) ? null : draft.description.trim(),
    expiresAt: dateInputToIso(draft.expiresAt),
    allowedModels: draft.allowAll ? [] : [...chosenModels],
    allowedResidencies: [...draft.residencies],
    allowedIpRanges: parseAddressList(draft.addresses),
    piiPolicy: draft.piiPolicy,
    contentGuardPolicy: draft.contentGuardPolicy,
    attachmentPolicy: draft.attachmentPolicy,
    allowProviderTools: draft.allowProviderTools,
    allowProviderStorage: draft.allowProviderStorage,
    requireMaxResidency: draft.requireMaxResidency,
    requestsPerMinute: parseInteger(draft.requestsPerMinute),
    tokensPerMinute: parseInteger(draft.tokensPerMinute),
    maxConcurrentRequests: parseInteger(draft.maxConcurrentRequests),
    requestPolicy,
  }
}

const limitText = (value: string, one: string, many: string) => (isBlank(value) ? null : `${value.trim()} ${value.trim() === '1' ? one : many}`)

/** What the form's Advanced section holds that differs from a new key, so that it can stay closed without hiding anything. */
export function changedSettings(draft: KeyDraft, role: IntegrationRole, integrationName: string | null | undefined): string {
  const parts = [
    !isBlank(draft.description) && 'description',
    draft.integrationId && `used through ${integrationName ?? 'an integration'}`,
    draft.residencies.length > 0 && draft.residencies.map((x) => RESIDENCY[x].label).join(' or '),
    draft.requireMaxResidency && 'residency header required',
    draft.piiPolicy !== 'RerouteToOnPrem' && `PII policy “${PII_LABEL[draft.piiPolicy]}”`,
    draft.contentGuardPolicy !== 'Off' && `content guard “${CONTENT_GUARD_LABEL[draft.contentGuardPolicy]}”`,
    draft.attachmentPolicy !== 'Allowed' && `attached files “${ATTACHMENT_LABEL[draft.attachmentPolicy]}”`,
    draft.allowProviderTools && 'provider tools allowed',
    draft.allowProviderStorage && 'provider storage allowed',
    !draft.allProviders && `only ${draft.providerNames.length === 1 ? draft.providerNames[0] : plural(draft.providerNames.length, 'provider')}`,
    !isBlank(draft.addresses) && role !== 'Assigned' && plural(parseAddressList(draft.addresses).length, 'client address', 'client addresses'),
    draft.requestsPerMinute.trim() !== '60' && (limitText(draft.requestsPerMinute, 'request per minute', 'requests per minute') ?? 'no request limit'),
    limitText(draft.tokensPerMinute, 'token per minute', 'tokens per minute'),
    limitText(draft.maxConcurrentRequests, 'request at once', 'requests at once'),
    Object.values(draft.policy).some((v) => !isBlank(v)) && 'request policy',
  ].filter((x): x is string => !!x)
  return parts.length ? `Changed from the default: ${parts.join(', ')}.` : DEFAULT_SETTINGS
}
