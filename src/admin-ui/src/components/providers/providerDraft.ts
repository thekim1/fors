import type { DataResidency, Provider, ProviderAuthMode, ProviderCapability, ProviderRequest, ProviderType } from '@/api/types'
import { TYPE_CAPABILITIES, authModesOf } from '@/utils/labels'
import { isBlank } from '@/utils/validation'
import { GEMINI_ADDRESS, awsRegion, bedrockAddress, cloudResidency, googlePlace, vertexAddress } from './cloudAddress'

/** A provider as the form edits it. The credential is only what is typed now: a stored one is never sent to the browser. */
export interface ProviderDraft {
  name: string
  displayName: string
  type: ProviderType
  baseUrl: string
  authMode: ProviderAuthMode
  credential: string
  clearCredential: boolean
  residency: DataResidency
  capabilities: ProviderCapability[]
  timeoutSeconds: string
  isEnabled: boolean
  autoUpdatePrices: boolean
  riksbankExchangeRate: boolean
  disableUnlistedModels: boolean
}

/** The id of each field's control, in the order they are shown: the first one with an error gets the focus. */
export const PROVIDER_FIELDS = {
  name: 'prov-name',
  displayName: 'prov-display',
  type: 'prov-type',
  // What the address of a provider at Amazon or Google follows from; the form's own, not the API's.
  region: 'prov-region',
  project: 'prov-project',
  location: 'prov-location',
  baseUrl: 'prov-url',
  authMode: 'prov-auth',
  credential: 'prov-credential',
  residency: 'prov-residency',
  capabilities: 'prov-capabilities',
  timeoutSeconds: 'prov-timeout',
} as const

export const NAME_RULE = 'Use only lower case letters, digits and hyphens, and start with a letter or a digit.'

/** Only an OpenAI-compatible server has endpoints to choose; other types serve what their API offers. */
export const choosesEndpoints = (type: ProviderType): boolean => TYPE_CAPABILITIES[type] === null

/** A provider's settings in the form; without a provider, a new one. */
export function toProviderDraft(provider: Provider | null | undefined): ProviderDraft {
  return {
    name: provider?.name ?? '',
    displayName: provider?.displayName ?? '',
    type: provider?.type ?? 'OpenAICompatible',
    baseUrl: provider?.baseUrl ?? '',
    authMode: provider?.authMode ?? 'None',
    credential: '',
    clearCredential: false,
    residency: provider?.residency ?? 'OnPrem',
    capabilities: [...(provider?.capabilities ?? ['ChatCompletions', 'Streaming', 'Embeddings'] as const)],
    timeoutSeconds: String(provider?.timeoutSeconds ?? 120),
    isEnabled: provider?.isEnabled ?? true,
    autoUpdatePrices: provider?.autoUpdatePrices ?? true,
    riksbankExchangeRate: provider?.riksbankExchangeRate ?? false,
    disableUnlistedModels: provider?.disableUnlistedModels ?? false,
  }
}

/** Whether the form wrote the address (from a region, a project and location, or Google's own), or nobody has. */
const isWritten = (baseUrl: string): boolean =>
  [bedrockAddress(awsRegion(baseUrl)), vertexAddress(googlePlace(baseUrl)), GEMINI_ADDRESS].includes(baseUrl) || isBlank(baseUrl)

/**
 * The draft with another type: with an authentication the type takes, and for a new provider the address and residency it
 * starts with. A saved provider keeps both, but for a residency that Amazon or Google cannot have.
 */
export function withType(draft: ProviderDraft, type: ProviderType, existing: Provider | null): ProviderDraft {
  const modes = authModesOf(type)
  const baseUrl = isWritten(draft.baseUrl) && (!existing || isBlank(draft.baseUrl)) ? (type === 'Gemini' ? GEMINI_ADDRESS : '') : draft.baseUrl
  const residency = (!existing || draft.residency === 'OnPrem' ? cloudResidency(type, baseUrl) : null) ?? draft.residency
  return { ...draft, type, authMode: modes.includes(draft.authMode) ? draft.authMode : modes[0]!, baseUrl, residency }
}

/** The draft with another address. The residency of a new provider follows it, until somebody chooses another one. */
export function withAddress(draft: ProviderDraft, baseUrl: string, existing: Provider | null): ProviderDraft {
  const follows = !existing && draft.residency === cloudResidency(draft.type, draft.baseUrl)
  return { ...draft, baseUrl, residency: (follows ? cloudResidency(draft.type, baseUrl) : null) ?? draft.residency }
}

/** Residencies the type cannot have, whatever the address: Amazon and Google run the models, and the Gemini API promises no country. */
export const excludedResidencies = (type: ProviderType): readonly DataResidency[] =>
  type === 'Gemini' ? ['OnPrem', 'Eu'] : type === 'VertexAI' || type === 'AmazonBedrock' ? ['OnPrem'] : []

/** What to enter as the credential, where that is more than a key of the provider's. */
export function credentialHint({ type, authMode }: Pick<ProviderDraft, 'type' | 'authMode'>): string {
  if (authMode === 'AwsAccessKey') return 'ACCESS_KEY_ID:SECRET_ACCESS_KEY of an IAM user that may call Amazon Bedrock.'
  if (authMode === 'GoogleServiceAccount') return 'Paste the whole JSON key file of a service account with the role Agent Platform User (roles/aiplatform.user).'
  if (type === 'AmazonBedrock') return 'A long-term Amazon Bedrock API key. A short-term key stops working within 12 hours.'
  return type === 'Gemini' ? 'A Gemini API key from Google AI Studio.' : ''
}

function parseUrl(value: string): URL | null {
  try {
    return new URL(value.trim())
  } catch {
    return null
  }
}

function addressError(value: string): string | false {
  if (isBlank(value)) return 'Enter the base URL of the provider.'
  const url = parseUrl(value)
  if (!url) return 'Enter a full URL, for example https://api.example.com/v1.'
  return url.protocol !== 'http:' && url.protocol !== 'https:' && 'The base URL must start with http:// or https://.'
}

function timeoutError(value: string): string | false {
  const seconds = Number(value)
  return (isBlank(value) || !Number.isFinite(seconds) || seconds < 1 || seconds > 900) && 'Enter a timeout between 1 and 900 seconds.'
}

/** What is missing for the address of a provider at Amazon or Google. */
function placeErrors({ type, baseUrl }: ProviderDraft) {
  const { project, location } = googlePlace(baseUrl)
  return {
    region: type === 'AmazonBedrock' && isBlank(baseUrl) && 'Enter the AWS region, for example eu-north-1.',
    project: type === 'VertexAI' && !project && 'Enter the ID of the Google Cloud project.',
    location: type === 'VertexAI' && !location && 'Enter the location, for example eu.',
  } as const
}

/** An access key and a service account are nothing to put in a header, nor the other way around. */
const hasOwnForm = (mode: ProviderAuthMode): boolean => mode === 'AwsAccessKey' || mode === 'GoogleServiceAccount'

/** What is wrong with the draft, by field. */
export function providerErrors(draft: ProviderDraft, existing: Provider | null) {
  // The server refuses to keep a stored credential when the address moves to another scheme, host or port.
  const keepsCredential = !!existing?.hasCredential && !draft.clearCredential && !draft.credential
  const address = parseUrl(draft.baseUrl)
  const place = placeErrors(draft)
  return {
    name: isBlank(draft.name) ? 'Give the provider a name.' : !/^[a-z0-9][a-z0-9-]*$/.test(draft.name.trim()) && NAME_RULE,
    ...place,
    baseUrl: !Object.values(place).some(Boolean) && addressError(draft.baseUrl),
    credential:
      keepsCredential &&
      (address !== null && address.origin !== parseUrl(existing.baseUrl)?.origin
        ? "Enter the credential again when you change the provider's address. The stored credential is never sent to a new address."
        : draft.authMode !== existing.authMode && (hasOwnForm(draft.authMode) || hasOwnForm(existing.authMode)) &&
          'Enter the credential again: the stored one is of another kind.'),
    capabilities: choosesEndpoints(draft.type) && draft.capabilities.length === 0 && 'Choose at least one endpoint the server offers.',
    timeoutSeconds: timeoutError(draft.timeoutSeconds),
  } satisfies Partial<Record<keyof typeof PROVIDER_FIELDS, string | false>>
}

/** The settings a valid draft sends both for a new provider and a changed one. */
export function fromProviderDraft(draft: ProviderDraft) {
  return {
    name: draft.name.trim(),
    displayName: draft.displayName.trim() || null,
    type: draft.type,
    baseUrl: draft.baseUrl.trim(),
    authMode: draft.authMode,
    residency: draft.residency,
    ...(choosesEndpoints(draft.type) ? { capabilities: draft.capabilities } : {}),
    timeoutSeconds: Number(draft.timeoutSeconds),
    isEnabled: draft.isEnabled,
    autoUpdatePrices: draft.autoUpdatePrices,
    ...(draft.type === 'Gdm' ? { riksbankExchangeRate: draft.riksbankExchangeRate } : {}),
    disableUnlistedModels: draft.disableUnlistedModels,
    ...(draft.clearCredential ? { credential: '' } : draft.credential ? { credential: draft.credential } : {}),
  } satisfies ProviderRequest
}
