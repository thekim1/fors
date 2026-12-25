import { describe, expect, it } from 'vitest'
import type { Model, Provider } from '@/api/types'
import { fromModelDraft, modelErrors, toModelDraft } from './modelDraft'
import { GEMINI_ADDRESS, bedrockAddress, vertexAddress } from './cloudAddress'
import { choosesEndpoints, fromProviderDraft, providerErrors, toProviderDraft, withAddress, withType, type ProviderDraft } from './providerDraft'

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

const wrongAt = (draft: ProviderDraft, existing: Provider | null) => Object.entries(providerErrors(draft, existing)).filter(([, message]) => message).map(([name]) => name)

describe('a provider at Amazon or Google', () => {
  const stockholm = bedrockAddress('eu-north-1')
  const vertexEu = vertexAddress({ project: 'p', location: 'eu' })
  const start = { ...toProviderDraft(null), name: 'cloud' }

  it('starts with what the type takes', () => {
    expect(withType(start, 'Gemini', null)).toMatchObject({ baseUrl: GEMINI_ADDRESS, authMode: 'Bearer', residency: 'External' })
    expect(withType(start, 'VertexAI', null)).toMatchObject({ baseUrl: '', authMode: 'GoogleServiceAccount', residency: 'External' })
    expect(withType(start, 'AmazonBedrock', null)).toMatchObject({ baseUrl: '', authMode: 'Bearer', residency: 'External' })
  })

  it('drops an address the form wrote for another type, never one that was typed', () => {
    const gemini = withType(start, 'Gemini', null)
    expect(withType(gemini, 'AmazonBedrock', null).baseUrl).toBe('')
    expect(withType(withAddress(withType(start, 'AmazonBedrock', null), stockholm, null), 'OpenAI', null).baseUrl).toBe('')
    expect(withType({ ...gemini, baseUrl: 'https://proxy.example.se/gemini' }, 'OpenAICompatible', null).baseUrl).toBe('https://proxy.example.se/gemini')
    // An access key is nothing for another type.
    expect(withType({ ...start, type: 'VertexAI', authMode: 'GoogleServiceAccount' }, 'OpenAI', null).authMode).toBe('None')
  })

  it('has the residency of its region, until somebody chooses another one', () => {
    const bedrock = withType(start, 'AmazonBedrock', null)
    const eu = withAddress(bedrock, stockholm, null)
    expect(eu.residency).toBe('Eu')
    expect(withAddress(eu, bedrockAddress('us-east-1'), null).residency).toBe('External')
    expect(withAddress({ ...eu, residency: 'External' }, bedrockAddress('eu-west-1'), null).residency).toBe('External')
  })

  it('keeps the address and residency of a saved provider, unless the type cannot have it', () => {
    // Gemini was reachable as an OpenAI-compatible server before it had a type of its own.
    const saved = { ...provider, baseUrl: GEMINI_ADDRESS, residency: 'External', authMode: 'Bearer' } as Provider
    const changed = withType(toProviderDraft(saved), 'Gemini', saved)
    expect(changed).toMatchObject({ type: 'Gemini', baseUrl: GEMINI_ADDRESS, residency: 'External', authMode: 'Bearer' })
    expect(wrongAt(changed, saved)).toEqual([]) // the stored key goes to the same address in the same way
    expect(withType(changed, 'OpenAICompatible', saved).baseUrl).toBe(GEMINI_ADDRESS)
    expect(withType(toProviderDraft(provider), 'AmazonBedrock', provider)).toMatchObject({ baseUrl: provider.baseUrl, residency: 'External' }) // was on-prem
    expect(withAddress(toProviderDraft({ ...saved, type: 'AmazonBedrock', baseUrl: bedrockAddress('us-east-1') } as Provider), stockholm, saved).residency).toBe('External')
  })

  it('needs a region, or a project and a location', () => {
    expect(wrongAt(withType(start, 'AmazonBedrock', null), null)).toEqual(['region'])
    expect(wrongAt(withType(start, 'VertexAI', null), null)).toEqual(['project', 'location'])
    expect(wrongAt({ ...withType(start, 'VertexAI', null), baseUrl: vertexAddress({ project: 'p', location: '' }) }, null)).toEqual(['location'])
    expect(wrongAt({ ...withType(start, 'VertexAI', null), baseUrl: vertexEu }, null)).toEqual([])
    expect(wrongAt({ ...withType(start, 'AmazonBedrock', null), baseUrl: 'https://proxy.example.se/bedrock' }, null)).toEqual([]) // no region to name
  })

  it('asks for the credential again when it is of another kind', () => {
    const saved = { ...provider, type: 'AmazonBedrock', baseUrl: stockholm, authMode: 'Bearer', residency: 'Eu' } as Provider
    const signed = { ...toProviderDraft(saved), authMode: 'AwsAccessKey' as const }
    expect(providerErrors(signed, saved).credential).toContain('another kind')
    expect(wrongAt({ ...signed, credential: 'AKIA:secret' }, saved)).toEqual([])
    expect(wrongAt({ ...signed, clearCredential: true }, saved)).toEqual([])
    expect(wrongAt({ ...toProviderDraft(provider), authMode: 'ApiKeyHeader' }, provider)).toEqual([]) // the same key in another header
  })
})
