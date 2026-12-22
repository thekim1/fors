import { describe, expect, it } from 'vitest'
import type { PriceRates } from '@/api/types'
import { emptyPriceDraft, formatAudioPrice, isPriceDraftEmpty, priceToDraft, samePrice, toNewPrice, validatePrice } from './priceDraft'

describe('priceDraft per-image price', () => {
  const base = { ...emptyPriceDraft(), input: '0', cached: '0', output: '0' }

  it('sends the per-picture price, and 0 when it is left empty', () => {
    expect(toNewPrice({ ...base, image: '0,04' }).perImageUsd).toBe(0.04)
    expect(toNewPrice(base).perImageUsd).toBe(0)
  })

  it('counts a typed per-picture price as a filled-in draft', () => {
    expect(isPriceDraftEmpty(emptyPriceDraft())).toBe(true)
    expect(isPriceDraftEmpty({ ...emptyPriceDraft(), image: '0.04' })).toBe(false)
  })

  it('sends a cache-write price only when one is typed', () => {
    expect(toNewPrice({ ...base, cacheWrite: '3,75' }).cacheWriteInputPerMillionUsd).toBe(3.75)
    expect(toNewPrice(base).cacheWriteInputPerMillionUsd).toBeNull()
    expect(isPriceDraftEmpty({ ...emptyPriceDraft(), cacheWrite: '3.75' })).toBe(false)
    expect(validatePrice({ ...base, cacheWrite: '-1' }).cacheWrite).toBeTruthy()
    expect(validatePrice({ ...base, cacheWrite: '' }).cacheWrite).toBeUndefined()
  })

  it('stores an audio duration price typed per second or per hour as the price per minute', () => {
    expect(toNewPrice({ ...base, audio: '0,006' }).audioPerMinuteUsd).toBe(0.006)
    expect(toNewPrice({ ...base, audio: '0.0001', audioUnit: 'second' }).audioPerMinuteUsd).toBe(0.006)
    expect(toNewPrice({ ...base, audio: '0.36', audioUnit: 'hour' }).audioPerMinuteUsd).toBe(0.006)
    expect(toNewPrice({ ...base, audio: '0.40', audioUnit: 'hour' }).audioPerMinuteUsd).toBe(0.0066666667)
    expect(toNewPrice({ ...base, audioUnit: 'hour' }).audioPerMinuteUsd).toBe(0)
    expect(isPriceDraftEmpty({ ...emptyPriceDraft(), audioUnit: 'hour' })).toBe(true)
  })

  it('shows an audio duration price in the unit it reads best in', () => {
    expect(formatAudioPrice(0.006)).toBe('0,006 per min')
    expect(formatAudioPrice(0.0066666667)).toBe('0,40 per hour')
    expect(formatAudioPrice(0.0010002)).toBe('0,0010002 per min')
  })

  it('sends the per-page price, and counts it as a filled-in draft', () => {
    expect(toNewPrice({ ...base, page: '0,10' }).perPageUsd).toBe(0.1)
    expect(toNewPrice(base).perPageUsd).toBe(0)
    expect(isPriceDraftEmpty({ ...emptyPriceDraft(), page: '0.10' })).toBe(false)
    expect(validatePrice({ ...base, page: '-1' }).page).toBeTruthy()
    expect(validatePrice({ ...base, page: '' }).page).toBeUndefined()
  })

  it('sends the per-megapixel price, and counts it as a filled-in draft', () => {
    expect(toNewPrice({ ...base, megapixel: '0,04' }).perMegapixelUsd).toBe(0.04)
    expect(toNewPrice(base).perMegapixelUsd).toBe(0)
    expect(isPriceDraftEmpty({ ...emptyPriceDraft(), megapixel: '0.04' })).toBe(false)
    expect(validatePrice({ ...base, megapixel: '-1' }).megapixel).toBeTruthy()
    expect(validatePrice({ ...base, megapixel: '' }).megapixel).toBeUndefined()
  })

  it('refuses a negative or non-numeric per-picture price but accepts an empty one', () => {
    expect(validatePrice(base)).toEqual({})
    expect(validatePrice({ ...base, image: '-1' }).image).toBeTruthy()
    expect(validatePrice({ ...base, image: 'abc' }).image).toBeTruthy()
    expect(validatePrice({ ...base, image: '0.04' }).image).toBeUndefined()
  })
})

describe('every rate of a price', () => {
  const all: Required<PriceRates> = {
    inputPerMillionUsd: 1,
    cachedInputPerMillionUsd: 2,
    outputPerMillionUsd: 3,
    audioPerMinuteUsd: 4,
    audioInputPerMillionUsd: 5,
    audioOutputPerMillionUsd: 6,
    perImageUsd: 7,
    perPageUsd: 8,
    perMegapixelUsd: 9,
    cacheWriteInputPerMillionUsd: 10,
  }

  it('survives the way to the form and back', () => {
    expect(toNewPrice(priceToDraft(all))).toEqual({ ...all, effectiveFrom: null })
  })

  it('counts when two prices are compared', () => {
    expect(samePrice(all, { ...all })).toBe(true)
    for (const rate of Object.keys(all) as (keyof PriceRates)[]) expect(samePrice(all, { ...all, [rate]: 99 }), rate).toBe(false)
  })

  it('is empty in the form when it is not charged, except the token prices', () => {
    const tokens = { inputPerMillionUsd: 0, cachedInputPerMillionUsd: 0, outputPerMillionUsd: 0 }
    expect(priceToDraft(tokens)).toEqual({ ...emptyPriceDraft(), input: '0', cached: '0', output: '0' })
    expect(samePrice(tokens, toNewPrice(priceToDraft(tokens)))).toBe(true)
    expect(priceToDraft(null)).toEqual(emptyPriceDraft())
  })
})
