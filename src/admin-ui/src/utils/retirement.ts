import type { Model } from '@/api/types'
import { formatDate, todayIso } from './format'
import type { Tone } from './labels'

/** From this many days before its retirement date a model in use is marked as a warning, so there is time to replace it. */
export const RETIRING_SOON_DAYS = 60

/**
 * What to say about a model's retirement date, null without one (docs/model-availability.md, Retirement dates). A passed
 * date is only said: providers move dates, and the model is known to be gone first when its provider stops listing it.
 */
export function retirement(model: Pick<Model, 'retiresOn' | 'isEnabled'>, today: string = todayIso()): { label: string; tone: Tone } | null {
  const date = model.retiresOn
  if (!date) return null
  // Both are yyyy-mm-dd, which Date.parse reads as midnight UTC, so the difference is whole days.
  const days = (Date.parse(date) - Date.parse(today)) / 86_400_000
  return {
    label: days < 0 ? `Retirement date passed ${formatDate(date)}` : `Retires ${formatDate(date)}`,
    tone: model.isEnabled && days <= RETIRING_SOON_DAYS ? 'warn' : 'neutral',
  }
}
