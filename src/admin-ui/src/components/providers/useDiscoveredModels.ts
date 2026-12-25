import { computed, reactive, ref, type Ref } from 'vue'
import type { DiscoveredModel, Model, PriceRates, Provider, UpdateModelRequest } from '@/api/types'
import { useModelsStore } from '@/stores/models'
import { changedProblem } from '@/utils/problem'
import { toggled } from '@/utils/toggled'
import { pendingUpdate, readPrice, unchanged, upstreamName } from './discoveredModels'
import { isPriceDraftEmpty, priceToDraft, samePrice, type PriceDraft, type PriceErrors, type PriceField } from './priceDraft'

interface Draft {
  features: string[]
  price: PriceDraft
}

/**
 * The models a provider offers and what the admin does with them in *Discover models*: choosing, editing, adding and
 * updating. The dialog fetches them; its list, rows and editor share this.
 */
export function useDiscoveredModels(provider: Ref<Provider | null>) {
  const models = useModelsStore()
  const found = ref<DiscoveredModel[] | null>(null)
  const selected = ref<Set<string>>(new Set())
  /** Edits made in the list. New models apply them when added; models already added save them on request. */
  const drafts = ref<Record<string, Draft>>({})
  const priceErrors = ref<Record<string, PriceErrors>>({})
  /** Whether a model is added switched on, where the admin chose something else than its default. */
  const switches = ref<Record<string, boolean>>({})
  /** The model whose editor is open. */
  const editing = ref<string | null>(null)

  function reset(): void {
    found.value = null
    selected.value = new Set()
    drafts.value = {}
    priceErrors.value = {}
    switches.value = {}
    editing.value = null
  }

  // What is known about a model

  const savedAs = (m: DiscoveredModel): Model | undefined =>
    models.items.find(
      (x) =>
        x.providerId === provider.value?.id &&
        x.upstreamModel === upstreamName(m) &&
        // GDM's docling and docling-advanced share an upstream model; their billing base model/name tells them apart.
        (provider.value?.type !== 'Gdm' || (x.baseModel ?? null) === (m.baseModel ?? null) || x.name === m.id),
    )
  /** Other providers with a model of the same name: clients then name the provider (provider/model); nothing falls back by itself. */
  const sharedWith = (m: DiscoveredModel): string[] =>
    !provider.value || m.alreadyAdded
      ? []
      : [...new Set(models.items.filter((x) => x.providerId !== provider.value!.id && x.name.toLowerCase() === m.id.toLowerCase()).map((x) => x.providerName ?? x.providerId))]
  const featuresOf = (m: DiscoveredModel): string[] => drafts.value[m.id]?.features ?? savedAs(m)?.features ?? m.features
  const priceOf = (m: DiscoveredModel): PriceRates | null => savedAs(m)?.currentPrice ?? m.price
  const pending = (m: DiscoveredModel) => pendingUpdate(m, savedAs(m))
  /** The price the model is added with: what the admin entered, else what the provider or a price list says. */
  const hasPrice = (m: DiscoveredModel): boolean => (drafts.value[m.id] ? !isPriceDraftEmpty(drafts.value[m.id]!.price) : !!m.price)
  /** Whether the admin has changed the price a new model is added with, so the one in the list no longer applies. */
  const priceChanged = (m: DiscoveredModel): boolean => {
    const draft = m.alreadyAdded ? undefined : drafts.value[m.id]
    return !!draft && JSON.stringify(draft.price) !== JSON.stringify(priceToDraft(m.price))
  }
  /** Without a price the cost is not counted, so such a model waits until someone switches it on. */
  const startsOn = (m: DiscoveredModel): boolean => switches.value[m.id] ?? hasPrice(m)
  const chosen = computed(() => (found.value ?? []).filter((m) => selected.value.has(m.id)))

  // Choosing and editing

  function select(list: readonly DiscoveredModel[], on: boolean): void {
    for (const m of list) {
      if (on) selected.value.add(m.id)
      else selected.value.delete(m.id)
    }
  }
  function setStartsOn(m: DiscoveredModel, on: boolean): void {
    switches.value[m.id] = on
  }
  /** The model's edits, or what they start from; reading them creates none. */
  const draftOf = (m: DiscoveredModel): Draft => drafts.value[m.id] ?? { features: [...featuresOf(m)], price: priceToDraft(priceOf(m)) }
  function edit(m: DiscoveredModel): Draft {
    drafts.value[m.id] ??= draftOf(m)
    return drafts.value[m.id]!
  }
  function toggleEditor(m: DiscoveredModel): void {
    if (editing.value !== m.id) edit(m)
    editing.value = editing.value === m.id ? null : m.id
  }
  function setFeature(m: DiscoveredModel, feature: string, on: boolean): void {
    const draft = edit(m)
    draft.features = toggled(draft.features, feature, on)
  }
  function setPrice(m: DiscoveredModel, field: PriceField, value: string): void {
    edit(m).price[field] = value
  }
  /** The price to save, null when none was entered, or undefined when it is wrong; then the fields say how. */
  function enteredPrice(m: DiscoveredModel) {
    const draft = drafts.value[m.id]
    if (!draft) return null
    const { price, errors } = readPrice(draft.price)
    priceErrors.value[m.id] = errors
    return Object.keys(errors).length ? undefined : price
  }

  // Saving

  /** Adds a model as chosen in the list. */
  async function add(m: DiscoveredModel, confirmSharedName: boolean): Promise<Model> {
    // An emptied draft means no price, also when one was suggested.
    const price = drafts.value[m.id] ? enteredPrice(m) : m.price
    const created = await models.create({
      providerId: provider.value!.id,
      name: m.id,
      upstreamModel: upstreamName(m),
      kind: m.kind,
      parameterProfile: m.parameterProfile,
      contextWindow: m.contextWindow,
      isEnabled: startsOn(m),
      features: featuresOf(m),
      ...(m.description ? { description: m.description } : {}),
      ...(m.baseModel ? { baseModel: m.baseModel } : {}),
      ...(m.publisher ? { publisher: m.publisher } : {}),
      // Suggested from the deployment type or inference profile; the admin can change it in the model.
      ...(m.residency ? { residency: m.residency } : {}),
      ...(m.retiresOn ? { providerRetiresOn: m.retiresOn } : {}),
      ...(price ? { price } : {}),
      ...(confirmSharedName ? { confirmSharedName: true } : {}),
    })
    m.alreadyAdded = true
    selected.value.delete(m.id)
    return created
  }

  /** When somebody else changed the model meanwhile, the list and the editor show the new values, to make the change again. */
  async function update(saved: Model, m: DiscoveredModel, change: Partial<UpdateModelRequest>): Promise<void> {
    try {
      await models.update(saved.id, { ...unchanged(saved), ...change })
    } catch (e) {
      if (changedProblem(e)) {
        await models.load()
        delete drafts.value[m.id]
      }
      throw e
    }
  }

  /** Saves the edits of a model that is already added; false when its price is wrong, and nothing is saved. */
  async function saveEdits(m: DiscoveredModel): Promise<boolean> {
    const saved = savedAs(m)
    const draft = drafts.value[m.id]
    const price = enteredPrice(m)
    if (!saved || !draft || price === undefined) return false
    await update(saved, m, { features: draft.features })
    if (price && saved.priceMode !== 'List' && !(saved.currentPrice && samePrice(price, saved.currentPrice))) await models.addPrice(saved.id, price)
    return true
  }

  /** Adds what the provider and models.dev report to a saved model. Tags and text set by hand are kept; nothing is removed. */
  async function updateFromProvider(m: DiscoveredModel): Promise<boolean> {
    const saved = savedAs(m)
    const news = pending(m)
    if (!saved || !news) return false
    const features = [...new Set([...saved.features, ...news.features])].sort()
    await update(saved, m, {
      features,
      contextWindow: news.context ?? saved.contextWindow,
      ...(news.description ? { description: news.description } : {}),
      ...(news.baseModel ? { baseModel: news.baseModel } : {}),
      ...(news.publisher ? { publisher: news.publisher } : {}),
    })
    if (drafts.value[m.id]) drafts.value[m.id]!.features = features
    return true
  }

  return reactive({
    provider, found, selected, priceErrors, editing, chosen,
    reset, savedAs, sharedWith, featuresOf, priceOf, pending, hasPrice, priceChanged, startsOn,
    select, setStartsOn, draftOf, toggleEditor, setFeature, setPrice, enteredPrice,
    add, saveEdits, updateFromProvider,
  })
}

export type DiscoveredModels = ReturnType<typeof useDiscoveredModels>
