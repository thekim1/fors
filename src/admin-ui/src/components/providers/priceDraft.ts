import type { NewPrice, PriceRates } from '@/api/types'
import { formatUsd } from '@/utils/format'

/** The unit an audio duration price is typed in. The API stores it per minute. */
export type AudioUnit = 'second' | 'minute' | 'hour'

const MINUTES: Record<AudioUnit, number> = { second: 1 / 60, minute: 1, hour: 60 }
export const AUDIO_UNIT_LABEL: Record<AudioUnit, string> = { second: 'per second', minute: 'per minute', hour: 'per hour' }
const AUDIO_UNIT_SHORT: Record<AudioUnit, string> = { second: 'per s', minute: 'per min', hour: 'per hour' }

export interface PriceDraft {
  input: string
  cached: string
  /** USD per 1M input tokens written to the prompt cache (Anthropic). Empty bills them at the input price. */
  cacheWrite: string
  output: string
  /** USD per {@link audioUnit} of input audio, for models billed by duration. Empty means 0. */
  audio: string
  audioUnit: AudioUnit
  /** USD per 1M audio input/output tokens (realtime, gpt-4o-transcribe). Empty means 0: billed as text tokens. */
  audioIn: string
  audioOut: string
  /** USD per generated picture, for image models billed per picture. Empty means 0. */
  image: string
  /** USD per converted document page (GDM docling). Empty means 0. */
  page: string
  /** USD per generated megapixel (GDM FLUX). Empty means 0. */
  megapixel: string
  from: string
}

export type PriceErrors = Partial<Record<keyof PriceDraft, string>>

/** The fields of a draft that hold a price. */
export type PriceField = Exclude<keyof PriceDraft, 'audioUnit' | 'from'>

/** The form field of every rate: a rate without one does not compile, so none is lost between the API and a form. */
const FIELD_OF: Record<keyof PriceRates, PriceField> = {
  inputPerMillionUsd: 'input',
  cachedInputPerMillionUsd: 'cached',
  cacheWriteInputPerMillionUsd: 'cacheWrite',
  outputPerMillionUsd: 'output',
  audioPerMinuteUsd: 'audio',
  audioInputPerMillionUsd: 'audioIn',
  audioOutputPerMillionUsd: 'audioOut',
  perImageUsd: 'image',
  perPageUsd: 'page',
  perMegapixelUsd: 'megapixel',
}
const RATES = Object.keys(FIELD_OF) as (keyof PriceRates)[]
const FIELDS = Object.values(FIELD_OF)
/** Token prices must be typed, 0 included; the others may be left empty. */
const REQUIRED: readonly PriceField[] = ['input', 'cached', 'output']

/** What a rate that is left out means. */
const unset = (rate: keyof PriceRates): number | null => (rate === 'cacheWriteInputPerMillionUsd' ? null : 0)

export const emptyPriceDraft = (): PriceDraft => ({ input: '', cached: '', cacheWrite: '', output: '', audio: '', audioUnit: 'minute', audioIn: '', audioOut: '', image: '', page: '', megapixel: '', from: '' })

export const isPriceDraftEmpty = (d: PriceDraft): boolean => FIELDS.every((f) => !d[f].trim()) && !d.from.trim()

/** The draft that shows a price; rates that are not charged are left empty, except the token prices. */
export function priceToDraft(p: NewPrice | null | undefined): PriceDraft {
  const draft = emptyPriceDraft()
  if (!p) return draft
  for (const rate of RATES) {
    const field = FIELD_OF[rate]
    const value = p[rate] ?? unset(rate)
    if (value !== unset(rate) || REQUIRED.includes(field)) draft[field] = String(value)
  }
  return draft
}

export const samePrice = (a: NewPrice, b: NewPrice): boolean => RATES.every((rate) => (a[rate] ?? unset(rate)) === (b[rate] ?? unset(rate)))

const parse = (value: string): number => Number(value.replace(/\s/g, '').replace(',', '.'))
const invalid = (value: string): boolean => value.trim() === '' || !Number.isFinite(parse(value)) || parse(value) < 0

export function validatePrice(d: PriceDraft): PriceErrors {
  const errors: PriceErrors = {}
  for (const field of FIELDS) {
    if ((REQUIRED.includes(field) || d[field].trim()) && invalid(d[field])) errors[field] = 'Enter a price of 0 or more.'
  }
  if (d.from && Number.isNaN(new Date(d.from).getTime())) errors.from = 'Enter a valid date and time.'
  return errors
}

/** A price per second or hour as the price per minute the API stores (ten decimals, so per hour round-trips). */
export const perMinute = (usd: number, unit: AudioUnit): number => Number((usd / MINUTES[unit]).toFixed(10))

/**
 * A stored per-minute price in the unit it reads best in: the first of minute, hour and second that needs at most
 * four decimals, e.g. `0,006 per min`, `0,40 per hour`. Falls back to per minute with up to eight decimals.
 */
export function formatAudioPrice(usdPerMinute: number, money: (usd: number) => string = formatUsd): string {
  const unit = (['minute', 'hour', 'second'] as const).find((u) => {
    const value = usdPerMinute * MINUTES[u]
    return Math.abs(value - Number(value.toFixed(4))) < 1e-8 && value >= 0.0001
  })
  return unit ? `${money(usdPerMinute * MINUTES[unit])} ${AUDIO_UNIT_SHORT[unit]}` : `${usdPerMinute.toLocaleString('sv-SE', { minimumFractionDigits: 2, maximumFractionDigits: 8 })} ${AUDIO_UNIT_SHORT.minute}`
}

/** A price per minute, megapixel, picture or page, e.g. `0,04 per image`; null for a model priced per token. `money` writes the amount. */
export function formatUnitPrice(p: PriceRates, money: (usd: number) => string = formatUsd): string | null {
  if (p.audioPerMinuteUsd) return formatAudioPrice(p.audioPerMinuteUsd, money)
  if (p.perMegapixelUsd) return `${money(p.perMegapixelUsd)} per MP`
  if (p.perImageUsd) return `${money(p.perImageUsd)} per image`
  if (p.perPageUsd) return `${money(p.perPageUsd)} per page`
  return null
}

export function toNewPrice(d: PriceDraft): NewPrice {
  const rate = (name: keyof PriceRates): number | null => {
    const typed = d[FIELD_OF[name]]
    if (!typed.trim()) return unset(name)
    return name === 'audioPerMinuteUsd' ? perMinute(parse(typed), d.audioUnit) : parse(typed)
  }
  return {
    ...(Object.fromEntries(RATES.map((name) => [name, rate(name)])) as unknown as PriceRates),
    effectiveFrom: d.from ? new Date(d.from).toISOString() : null,
  }
}
