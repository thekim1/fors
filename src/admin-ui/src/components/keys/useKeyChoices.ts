import { computed, reactive, type Ref } from 'vue'
import { useModelOptions, type ModelOption } from '@/composables/useModelOptions'
import { useAuthStore } from '@/stores/auth'
import { useProvidersStore } from '@/stores/providers'
import type { KeyDraft } from './keyDraft'

export type KeyChoices = ReturnType<typeof useKeyChoices>

/** The providers and models a key can be limited to. The models offered are those of the chosen providers. */
export function useKeyChoices(draft: Ref<KeyDraft>) {
  const auth = useAuthStore()
  const providers = useProvidersStore()
  const { options: known, loading, error, load: loadModels } = useModelOptions()

  // Only gateway-admin can list providers; for everyone else the key's providers are left unchanged.
  const canPickProviders = computed(() => auth.isGatewayAdmin)
  const providerChoices = computed(() => {
    const listed = providers.items.map((p) => ({ name: p.name, label: p.displayName ?? p.name, residency: p.residency }))
    const extra = draft.value.providerNames.filter((n) => !listed.some((k) => k.name.toLowerCase() === n.toLowerCase())).map((name) => ({ name, label: name, residency: null }))
    return [...listed, ...extra]
  })

  /** In lower case; null = models are not limited by provider. */
  const chosenProviders = computed(() =>
    !canPickProviders.value || draft.value.allProviders || draft.value.providerNames.length === 0 ? null : draft.value.providerNames.map((n) => n.toLowerCase()))
  /** Names without provider information (non-admin catalogue) always count as served. */
  const isServed = (option: ModelOption) =>
    chosenProviders.value === null || option.providers.length === 0 || option.providers.some((p) => chosenProviders.value!.includes(p.toLowerCase()))

  /** Models already on the key stay visible even if they are no longer in the catalogue. */
  const models = computed<ModelOption[]>(() => {
    const extra = draft.value.models.filter((m) => !known.value.some((o) => o.name === m)).map((name) => ({ name, source: 'model' as const, residencies: [], providers: [] }))
    return [...known.value.filter(isServed), ...extra]
  })
  /** Chosen models the chosen providers do not serve are left out and named, not forgotten: another provider may be next. */
  const leftOut = computed(() => draft.value.models.filter((name) => {
    const option = known.value.find((o) => o.name === name)
    return !!option && !isServed(option)
  }))

  function load(): void {
    void loadModels()
    if (canPickProviders.value && !providers.loaded) void providers.load()
  }

  return reactive({
    canPickProviders,
    providers: providerChoices,
    models,
    modelsLoading: loading,
    modelsError: error,
    loadModels,
    /** Only models of the chosen providers are offered. */
    byProvider: computed(() => chosenProviders.value !== null),
    leftOut,
    chosenModels: computed(() => draft.value.models.filter((m) => !leftOut.value.includes(m))),
    load,
  })
}
