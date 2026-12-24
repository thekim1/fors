import { describe, expect, it } from 'vitest'
import type { Model, Provider } from '@/api/types'
import { fromModelDraft, modelErrors, toModelDraft } from './modelDraft'
import { choosesEndpoints, fromProviderDraft, providerErrors, toProviderDraft } from './providerDraft'

const model = {
  id: 'm', providerId: 'p', name: 'chat', upstreamModel: 'gpt', kind: 'Chat', parameterProfile: 'Standard', contextWindow: 128000, maxOutputTokens: null,
  isEnabled: false, features: ['vision'], autoUpdatePrice: false, description: 'Snabb', baseModel: null, residencyOverride: 'Eu', publisher: 'Cohere',
  requestBaseUrl: 'https://r.example.org/v2', requestAuthMode: 'Bearer', retiresOnOverride: '2027-06-01',
} as unknown as Model
const plain = { foundry: false, foundryRerank: false }

describe('a model as the form edits it', () => {
  it('sends what it was filled with when nothing is changed', () => {
    expect(fromModelDraft(toModelDraft(model), { foundry: true, foundryRerank: true })).toEqual({
      name: 'chat', upstreamModel: 'gpt', kind: 'Chat', parameterProfile: 'Standard', contextWindow: 128000, maxOutputTokens: null, isEnabled: false,
      features: ['vision'], autoUpdatePrice: false, description: 'Snabb', baseModel: '', residency: 'Eu', publisher: 'Cohere',
      requestBaseUrl: 'https://r.example.org/v2', requestAuthMode: 'Bearer', retiresOn: '2027-06-01',
    })
  })

  it('removes what only a Foundry reranker has, and leaves the publisher alone elsewhere', () => {
    const sent = fromModelDraft(toModelDraft(model), plain)
    expect(sent).toMatchObject({ requestBaseUrl: '', requestAuthMode: null })
    expect(sent).not.toHaveProperty('publisher')
  })

  it.each([
    [{ name: ' ' }, 'name'],
    [{ upstreamModel: '' }, 'upstreamModel'],
    [{ contextWindow: '0' }, 'contextWindow'],
    [{ contextWindow: 'många' }, 'contextWindow'],
    [{ maxOutputTokens: '1,5' }, 'maxOutputTokens'],
    [{ contextWindow: '1000', maxOutputTokens: '1001' }, 'maxOutputTokens'],
  ])('%j is wrong at %s', (change, field) => {
    const errors = modelErrors({ ...toModelDraft(model), ...change }, plain)
    expect(Object.entries(errors).filter(([, message]) => message).map(([name]) => name)).toEqual([field])
  })

  it('checks the request address of a Foundry reranker only', () => {
    const draft = { ...toModelDraft(model), requestBaseUrl: 'cohere/v2' }
    expect(modelErrors(draft, { foundry: true, foundryRerank: true }).requestBaseUrl).toContain('absolute address')
    expect(modelErrors(draft, plain).requestBaseUrl).toBe(false)
  })
})

const provider = {
  id: 'p', name: 'vllm', displayName: null, type: 'OpenAICompatible', baseUrl: 'https://llm.example.org/v1', authMode: 'Bearer', hasCredential: true, residency: 'OnPrem',
  capabilities: ['ChatCompletions'], timeoutSeconds: 60, isEnabled: true, autoUpdatePrices: false, riksbankExchangeRate: true, disableUnlistedModels: true,
} as unknown as Provider

describe('a provider as the form edits it', () => {
  it('sends what it was filled with when nothing is changed, and no credential', () => {
    expect(fromProviderDraft(toProviderDraft(provider))).toEqual({
      name: 'vllm', displayName: null, type: 'OpenAICompatible', baseUrl: 'https://llm.example.org/v1', authMode: 'Bearer', residency: 'OnPrem',
      capabilities: ['ChatCompletions'], timeoutSeconds: 60, isEnabled: true, autoUpdatePrices: false, disableUnlistedModels: true,
    })
  })

  it('sends endpoints and the exchange rate only for the types that have them', () => {
    const gdm = fromProviderDraft({ ...toProviderDraft(provider), type: 'Gdm' })
    expect(choosesEndpoints('Gdm')).toBe(false)
    expect(gdm).toMatchObject({ riksbankExchangeRate: true })
    expect(gdm).not.toHaveProperty('capabilities')
  })

  it('replaces or removes the stored credential only when asked', () => {
    const draft = toProviderDraft(provider)
    expect(fromProviderDraft({ ...draft, credential: 'ny' })).toMatchObject({ credential: 'ny' })
    expect(fromProviderDraft({ ...draft, credential: 'ny', clearCredential: true })).toMatchObject({ credential: '' })
  })

  it.each([
    [{ name: '' }, 'name'],
    [{ baseUrl: '' }, 'baseUrl'],
    [{ baseUrl: 'ftp://llm.example.org', credential: 'x' }, 'baseUrl'],
    [{ baseUrl: 'https://other.example.org/v1' }, 'credential'],
    [{ timeoutSeconds: '901' }, 'timeoutSeconds'],
    [{ timeoutSeconds: '' }, 'timeoutSeconds'],
  ])('%j is wrong at %s', (change, field) => {
    const errors = providerErrors({ ...toProviderDraft(provider), ...change }, provider)
    expect(Object.entries(errors).filter(([, message]) => message).map(([name]) => name)).toEqual([field])
  })
})
