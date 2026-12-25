import { describe, expect, it } from 'vitest'
import { GEMINI_ADDRESS, awsRegion, bedrockAddress, cloudResidency, googlePlace, vertexAddress } from './cloudAddress'

const vertex = (location: string, project = 'my-project') => vertexAddress({ project, location })

describe('the address of Amazon Bedrock', () => {
  it.each([
    ['eu-north-1', 'https://bedrock-runtime.eu-north-1.amazonaws.com'],
    [' EU-North-1 ', 'https://bedrock-runtime.eu-north-1.amazonaws.com'],
    ['eusc-de-east-1', 'https://bedrock-runtime.eusc-de-east-1.amazonaws.eu'], // the AWS European Sovereign Cloud
    ['eu/north.1', 'https://bedrock-runtime.eunorth1.amazonaws.com'], // nothing typed as a region changes the rest of the address
    ['', ''],
  ])('of the region %j is %j', (region, address) => expect(bedrockAddress(region)).toBe(address))

  it.each([
    ['https://bedrock-runtime.eu-north-1.amazonaws.com', 'eu-north-1'],
    ['https://bedrock-runtime.eu.amazonaws.com', 'eu'], // half typed: the field shows what was typed
    ['https://bedrock-runtime-fips.us-east-1.amazonaws.com/openai/v1', 'us-east-1'],
    ['https://vpce-0a1b.bedrock-runtime.eu-west-1.vpce.amazonaws.com', 'eu-west-1'],
    ['https://proxy.example.se/bedrock-runtime.eu-north-1.amazonaws.com', ''],
    ['', ''],
  ])('%j names the region %j', (address, region) => expect(awsRegion(address)).toBe(region))
})

describe('the address of Vertex AI', () => {
  it.each([
    ['eu', 'https://aiplatform.eu.rep.googleapis.com/v1/projects/my-project/locations/eu'],
    ['global', 'https://aiplatform.googleapis.com/v1/projects/my-project/locations/global'],
    ['europe-west4', 'https://europe-west4-aiplatform.googleapis.com/v1/projects/my-project/locations/europe-west4'],
  ])('in the location %j is %j', (location, address) => expect(vertex(location)).toBe(address))

  it('keeps what is typed so far, in either order', () => {
    const projectFirst = vertexAddress({ project: 'my-project', location: '' })
    expect(googlePlace(projectFirst)).toEqual({ project: 'my-project', location: '' })
    const locationFirst = vertexAddress({ ...googlePlace(''), location: 'EU' })
    expect(googlePlace(locationFirst)).toEqual({ project: '', location: 'eu' })
    expect(vertexAddress({ ...googlePlace(locationFirst), project: 'my-project' })).toBe(vertex('eu'))
  })

  it('reads an address copied from Google, and takes a project of an organisation domain', () => {
    expect(googlePlace('https://europe-west1-aiplatform.googleapis.com/v1/projects/p/locations/europe-west1/endpoints/openapi')).toEqual({ project: 'p', location: 'europe-west1' })
    expect(vertex('eu', ' example.se:p1/x ')).toContain('/projects/example.se:p1x/locations/eu')
  })
})

describe('where a provider at Amazon or Google processes data', () => {
  it.each([
    ['AmazonBedrock', bedrockAddress('eu-north-1'), 'Eu'],
    ['AmazonBedrock', bedrockAddress('eusc-de-east-1'), 'Eu'],
    ['AmazonBedrock', bedrockAddress('eu-west-2'), 'External'], // London
    ['AmazonBedrock', bedrockAddress('eu-central-2'), 'External'], // Zürich
    ['AmazonBedrock', bedrockAddress('us-east-1'), 'External'],
    ['AmazonBedrock', bedrockAddress('eu'), 'External'], // not a region yet
    ['AmazonBedrock', '', 'External'],
    ['VertexAI', vertex('eu'), 'Eu'],
    ['VertexAI', vertex('europe-north1'), 'Eu'],
    ['VertexAI', vertex('europe-west2'), 'External'],
    ['VertexAI', vertex('europe-west6'), 'External'],
    ['VertexAI', vertex('global'), 'External'],
    ['Gemini', GEMINI_ADDRESS, 'External'],
    ['OpenAI', 'https://api.openai.com/v1', null],
  ] as const)('%s at %s: %s', (type, address, residency) => expect(cloudResidency(type, address)).toBe(residency))
})
