import type { DataResidency, Model, ModelKind, ParameterProfile, ProviderAuthMode, UpdateModelRequest } from '@/api/types'
import { isBlank, parseInteger } from '@/utils/validation'

/** A model as the form edits it: numbers and dates as text, and '' where the provider's setting applies. */
export interface ModelDraft {
  providerId: string
  name: string
  upstreamModel: string
  kind: ModelKind
  parameterProfile: ParameterProfile
  contextWindow: string
  maxOutputTokens: string
  isEnabled: boolean
  features: string[]
  autoUpdatePrice: boolean
  description: string
  baseModel: string
  /** '' = the provider's. */
  residency: DataResidency | ''
  publisher: string
  requestBaseUrl: string
  /** '' = as the provider does. */
  requestAuthMode: ProviderAuthMode | ''
  /** The admin's retirement date (yyyy-mm-dd); '' = the provider's. */
  retiresOn: string
}

/** The id of each field's control, in the order they are shown: the first one with an error gets the focus. */
export const MODEL_FIELDS = {
  providerId: 'model-provider',
  name: 'model-name',
  upstreamModel: 'model-upstream',
  kind: 'model-kind',
  residency: 'model-residency',
  publisher: 'model-publisher',
  requestBaseUrl: 'model-request-url',
  requestAuthMode: 'model-request-auth',
  parameterProfile: 'model-profile',
  contextWindow: 'model-context',
  maxOutputTokens: 'model-max-output',
  retiresOn: 'model-retires-on',
} as const

/** A model's settings in the form; without a model, a new one of this provider. */
export function toModelDraft(model: Model | null | undefined, providerId = ''): ModelDraft {
  return {
    providerId: model?.providerId ?? providerId,
    name: model?.name ?? '',
    upstreamModel: model?.upstreamModel ?? '',
    kind: model?.kind ?? 'Chat',
    parameterProfile: model?.parameterProfile ?? 'Standard',
    contextWindow: model?.contextWindow?.toString() ?? '',
    maxOutputTokens: model?.maxOutputTokens?.toString() ?? '',
    isEnabled: model?.isEnabled ?? true,
    features: [...(model?.features ?? [])],
    autoUpdatePrice: model?.autoUpdatePrice ?? true,
    description: model?.description ?? '',
    baseModel: model?.baseModel ?? '',
    residency: model?.residencyOverride ?? '',
    publisher: model?.publisher ?? '',
    requestBaseUrl: model?.requestBaseUrl ?? '',
    requestAuthMode: model?.requestAuthMode ?? '',
    retiresOn: model?.retiresOnOverride ?? '',
  }
}

/** What the model's provider makes of it. */
export interface ServedBy {
  /** On Azure AI Foundry, where a model has a publisher. */
  foundry: boolean
  /** A reranker on Azure AI Foundry is called at its publisher's API, not the OpenAI v1 API: it has an address of its own. */
  foundryRerank: boolean
}

function tokensError(value: string): string | false {
  if (isBlank(value)) return false
  const parsed = parseInteger(value)
  return parsed === null || Number.isNaN(parsed) || parsed < 1 ? 'Enter a whole number of tokens, 1 or higher.' : false
}

function outputError({ contextWindow, maxOutputTokens }: ModelDraft): string | false {
  const wrong = tokensError(maxOutputTokens)
  if (wrong || isBlank(maxOutputTokens) || isBlank(contextWindow) || tokensError(contextWindow)) return wrong
  return parseInteger(maxOutputTokens)! > parseInteger(contextWindow)! ? 'The output limit cannot be larger than the context window.' : false
}

/** What is wrong with the draft, by field. */
export function modelErrors(draft: ModelDraft, { foundryRerank }: ServedBy) {
  const address = draft.requestBaseUrl.trim()
  return {
    providerId: !draft.providerId && 'Choose the provider that serves this model.',
    name: isBlank(draft.name) && 'Give the model a name.',
    upstreamModel: isBlank(draft.upstreamModel) && 'Enter the model name the provider expects.',
    contextWindow: tokensError(draft.contextWindow),
    maxOutputTokens: outputError(draft),
    requestBaseUrl:
      foundryRerank && address !== '' && !/^https?:\/\/[^\s/]+/i.test(address) &&
      'Enter an absolute address, e.g. https://<resource>.services.ai.azure.com/providers/cohere/v2.',
  } satisfies Partial<Record<keyof typeof MODEL_FIELDS, string | false>>
}

/** The settings a valid draft sends both for a new model and a changed one. */
export function fromModelDraft(draft: ModelDraft, { foundry, foundryRerank }: ServedBy) {
  return {
    name: draft.name.trim(),
    upstreamModel: draft.upstreamModel.trim(),
    kind: draft.kind,
    parameterProfile: draft.parameterProfile,
    contextWindow: parseInteger(draft.contextWindow),
    maxOutputTokens: parseInteger(draft.maxOutputTokens),
    isEnabled: draft.isEnabled,
    features: draft.features,
    autoUpdatePrice: draft.autoUpdatePrice,
    description: draft.description.trim(),
    baseModel: draft.baseModel.trim(),
    residency: draft.residency || null,
    retiresOn: draft.retiresOn,
    // A request address and authentication belong to a Foundry reranker only; otherwise they are removed.
    requestBaseUrl: foundryRerank ? draft.requestBaseUrl.trim() : '',
    requestAuthMode: foundryRerank && draft.requestAuthMode ? draft.requestAuthMode : null,
    ...(foundry ? { publisher: draft.publisher.trim() } : {}),
  } satisfies UpdateModelRequest
}
