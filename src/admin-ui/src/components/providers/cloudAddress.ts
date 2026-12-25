import type { DataResidency, ProviderType } from '@/api/types'

/**
 * A provider at Amazon or Google has an address that follows from what an admin knows: an AWS region, or a Google Cloud
 * project and location. The form asks for those and writes the address, which stays the only thing that is saved, so that a
 * VPC endpoint or a proxy can be entered too. The backend decides (BedrockEndpoint and VertexEndpoint in the domain):
 * nothing here has to know which regions exist.
 */

/** The OpenAI-compatible endpoint of the Gemini API (GeminiEndpoint.DefaultBaseUrl). */
export const GEMINI_ADDRESS = 'https://generativelanguage.googleapis.com/v1beta/openai'

/** What is typed as a region, project or location, without anything that would change the rest of the address. */
const part = (value: string): string => value.trim().replace(/[^\w.:-]/g, '')
const place = (value: string): string => part(value).toLowerCase()

/** The AWS region an address names, as far as it is typed; '' for one that names none, such as a proxy's. */
export const awsRegion = (baseUrl: string): string => /^https?:\/\/(?:[^/]+\.)?bedrock(?:-runtime)?(?:-fips)?\.([\w-]+)\./i.exec(baseUrl)?.[1]?.toLowerCase() ?? ''

/** Bedrock's runtime endpoint in a region; the AWS European Sovereign Cloud (eusc-…) has a domain of its own. */
export function bedrockAddress(region: string): string {
  const name = place(region).replaceAll('.', '')
  return name && `https://bedrock-runtime.${name}.${name.startsWith('eusc-') ? 'amazonaws.eu' : 'amazonaws.com'}`
}

export interface GooglePlace {
  project: string
  location: string
}

/** The project and location a Vertex AI address names, as far as they are typed. */
export function googlePlace(baseUrl: string): GooglePlace {
  const match = /\/projects\/([^/?#]*)\/locations\/([^/?#]*)/i.exec(baseUrl)
  return { project: match?.[1] ?? '', location: match?.[2]?.toLowerCase() ?? '' }
}

/** Vertex AI for a project in a location: one host for global, one kind for the multi-regions (eu, us) and one for the regions. */
export function vertexAddress({ project, location }: GooglePlace): string {
  const where = place(location)
  const host = !where || where === 'global' ? 'aiplatform.googleapis.com' : where.includes('-') ? `${where}-aiplatform.googleapis.com` : `aiplatform.${where}.rep.googleapis.com`
  return `https://${host}/v1/projects/${part(project)}/locations/${where}`
}

/** London and Zürich have European names but are outside the EU/EEA. */
const OUTSIDE_EU = ['eu-west-2', 'eu-central-2', 'europe-west2', 'europe-west6']
const EU_REGION = /^(eu|eusc-[a-z]+)-[a-z]+-\d+$/
const EU_LOCATION = /^(eu|europe-[a-z]+\d+)$/

/** Where a provider at Amazon or Google processes data, as its address says; null for the types where only the admin knows. */
export function cloudResidency(type: ProviderType, baseUrl: string): DataResidency | null {
  const inEu = (name: string, pattern: RegExp): DataResidency => (pattern.test(name) && !OUTSIDE_EU.includes(name) ? 'Eu' : 'External')
  if (type === 'AmazonBedrock') return inEu(awsRegion(baseUrl), EU_REGION)
  if (type === 'VertexAI') return inEu(googlePlace(baseUrl).location, EU_LOCATION)
  return type === 'Gemini' ? 'External' : null
}
