import type { DiscoveredModel, Model, PriceRates, UpdateModelRequest } from '@/api/types'
import { isPriceDraftEmpty, toNewPrice, validatePrice, type PriceDraft, type PriceErrors, type PriceField } from './priceDraft'

/** What the list of discovered models shows, and in which order. */
export interface ModelFilters {
  search: string
  kind: string
  feature: string
  state: 'all' | 'new' | 'added'
  sort: 'name' | 'context' | 'priceAsc' | 'priceDesc'
}
export const ALL = 'all'
export const noFilters = (): ModelFilters => ({ search: '', kind: ALL, feature: ALL, state: ALL, sort: 'name' })

/** The tags and price the list shows for a model: the admin's edits and the saved model come before what the provider says. */
export interface Shown {
  featuresOf: (m: DiscoveredModel) => string[]
  priceOf: (m: DiscoveredModel) => PriceRates | null
}

/** The models that match, sorted. A context window or price that is not known comes last. */
export function filterModels(all: readonly DiscoveredModel[], f: ModelFilters, { featuresOf, priceOf }: Shown): DiscoveredModel[] {
  const q = f.search.trim().toLowerCase()
  const byId = (a: DiscoveredModel, b: DiscoveredModel): number => a.id.localeCompare(b.id)
  const byPrice = (a: DiscoveredModel, b: DiscoveredModel): number => {
    const x = priceOf(a)?.inputPerMillionUsd
    const y = priceOf(b)?.inputPerMillionUsd
    if (x == null || y == null) return x == null && y == null ? byId(a, b) : x == null ? 1 : -1
    return (f.sort === 'priceAsc' ? x - y : y - x) || byId(a, b)
  }
  const order = {
    name: (a: DiscoveredModel, b: DiscoveredModel) => a.id.localeCompare(b.id, 'sv', { numeric: true }),
    context: (a: DiscoveredModel, b: DiscoveredModel) => (b.contextWindow ?? -1) - (a.contextWindow ?? -1) || byId(a, b),
    priceAsc: byPrice,
    priceDesc: byPrice,
  }[f.sort]
  return all
    .filter(
      (m) =>
        (!q || m.id.toLowerCase().includes(q) || featuresOf(m).some((tag) => tag.includes(q))) &&
        (f.kind === ALL || m.kind === f.kind) &&
        (f.feature === ALL || featuresOf(m).includes(f.feature)) &&
        (f.state === ALL || m.alreadyAdded === (f.state === 'added')),
    )
    .sort(order)
}

/** What the provider expects as the model's name. */
export const upstreamName = (m: DiscoveredModel): string => m.upstreamModel ?? m.id

/** What discovery knows that a saved model lacks. */
export interface PendingUpdate {
  features: string[]
  context: number | null
  description: string | null
  baseModel: string | null
  publisher: string | null
}

/**
 * What discovery knows that the saved model lacks: capabilities, context window, description, the model behind a deployment
 * and its publisher; null when there is nothing. A residency is never changed here: the admin decides it in the model.
 */
export function pendingUpdate(m: DiscoveredModel, saved: Model | undefined): PendingUpdate | null {
  if (!saved) return null
  const features = m.features.filter((f) => !saved.features.includes(f))
  const context = saved.contextWindow == null ? m.contextWindow : null
  const description = !saved.description && m.description ? m.description : null
  const baseModel = !saved.baseModel && m.baseModel && m.baseModel !== saved.upstreamModel ? m.baseModel : null
  const publisher = !saved.publisher && m.publisher ? m.publisher : null
  return features.length || context != null || description || baseModel || publisher ? { features, context, description, baseModel, publisher } : null
}

/** A saved model as a request that changes nothing: a PUT replaces these fields, so what the admin set must be sent along. */
export const unchanged = (saved: Model): UpdateModelRequest => ({
  version: saved.version,
  name: saved.name,
  upstreamModel: saved.upstreamModel,
  kind: saved.kind,
  parameterProfile: saved.parameterProfile,
  contextWindow: saved.contextWindow,
  maxOutputTokens: saved.maxOutputTokens,
  isEnabled: saved.isEnabled,
  features: saved.features,
  residency: saved.residencyOverride,
  requestAuthMode: saved.requestAuthMode,
})

export interface PriceInput {
  key: PriceField
  label: string
  hint?: string
}

/** The prices to ask for: tokens always, the others for the kinds they apply to and for a model that already has one. */
export function priceInputs({ kind }: DiscoveredModel, price: PriceRates | null): PriceInput[] {
  const speech = kind === 'Realtime' || kind === 'Transcription' || kind === 'SpeechTranslation'
  const audioHint = 'Empty bills audio as text.'
  const inputs: (PriceInput | false)[] = [
    { key: 'input', label: 'Input' },
    { key: 'cached', label: 'Cached input', hint: 'Defaults to input.' },
    { key: 'output', label: 'Output' },
    (speech || !!price?.audioInputPerMillionUsd) && { key: 'audioIn', label: 'Audio input', hint: audioHint },
    (speech || !!price?.audioInputPerMillionUsd) && { key: 'audioOut', label: 'Audio output', hint: audioHint },
    (speech || kind === 'SpeechSynthesis' || !!price?.audioPerMinuteUsd) && { key: 'audio', label: 'Audio duration', hint: 'USD per minute of audio.' },
    (kind === 'DocumentConversion' || !!price?.perPageUsd) && { key: 'page', label: 'Document page', hint: 'USD per converted page.' },
    (kind === 'Image' || !!price?.perImageUsd) && { key: 'image', label: 'Image', hint: 'USD per picture.' },
    (kind === 'Image' || !!price?.perMegapixelUsd) && { key: 'megapixel', label: 'Image megapixel', hint: 'USD per megapixel (width × height × count).' },
  ]
  return inputs.filter((i) => i !== false)
}

/** The price an admin typed, null when none was, and what is wrong with it (then there is no price to save). */
export function readPrice(typed: PriceDraft): { price: ReturnType<typeof toNewPrice> | null; errors: PriceErrors } {
  if (isPriceDraftEmpty(typed)) return { price: null, errors: {} }
  const draft = { ...typed, from: '' }
  // Duration/picture/page/megapixel-only prices have no token prices: store zeroes rather than making the admin fill them.
  if ([draft.audio, draft.image, draft.page, draft.megapixel].some((p) => p.trim()) && !draft.input.trim() && !draft.output.trim()) {
    draft.input = draft.cached = draft.output = '0'
  }
  // Many providers charge the same for cached input, so an empty cached price is filled in rather than rejected.
  else if (!draft.cached.trim() && draft.input.trim()) draft.cached = draft.input
  const errors = validatePrice(draft)
  return { price: Object.keys(errors).length ? null : toNewPrice(draft), errors }
}
