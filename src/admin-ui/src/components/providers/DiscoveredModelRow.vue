<script setup lang="ts">
import { computed } from 'vue'
import type { DiscoveredModel } from '@/api/types'
import { formatNumber, formatUsd } from '@/utils/format'
import { KIND_LABEL, NO_PRICE, RESIDENCY, featureLabel } from '@/utils/labels'
import { retirement } from '@/utils/retirement'
import UiBadge from '../ui/UiBadge.vue'
import UiButton from '../ui/UiButton.vue'
import DiscoveredModelEditor from './DiscoveredModelEditor.vue'
import type { DiscoveredModels } from './useDiscoveredModels'

/** One model in *Discover models*: what is known about it, whether to add it, and its editor. */
const props = defineProps<{ model: DiscoveredModel; list: DiscoveredModels; updating: boolean }>()
const emit = defineEmits<{ (e: 'update'): void }>()

const saved = computed(() => props.list.savedAs(props.model))
const selected = computed(() => props.list.selected.has(props.model.id))
const editing = computed(() => props.list.editing === props.model.id)
const features = computed(() => props.list.featuresOf(props.model))
const pending = computed(() => props.list.pending(props.model))
const sharedWith = computed(() => props.list.sharedWith(props.model))
const hasPrice = computed(() => props.list.hasPrice(props.model))
const price = computed(() => (props.list.priceChanged(props.model) ? null : props.list.priceOf(props.model)))
/** A suggested price is shown until the model is added with a price of its own. */
const suggestedFrom = computed(() => (saved.value?.currentPrice ? null : props.model.priceSource))
/** What the provider says; an added model's own date and state count when it has them. */
const retiring = computed(() => retirement(saved.value ?? { retiresOn: props.model.retiresOn, isEnabled: true }))
</script>

<template>
  <li>
    <div class="flex items-start gap-3 px-3 py-2" :class="model.alreadyAdded ? 'text-fg-2' : 'hover:bg-hover'">
      <input
        :id="`discover-${model.id}`"
        type="checkbox"
        class="mt-1"
        :aria-label="`Select ${model.id}`"
        :checked="model.alreadyAdded || selected"
        :disabled="model.alreadyAdded"
        @change="list.select([model], ($event.target as HTMLInputElement).checked)"
      />
      <span class="flex min-w-0 flex-1 flex-col gap-0.5">
        <span class="break-all font-mono text-small">{{ model.id }}</span>
        <span v-if="model.description" class="text-caption text-fg-2">{{ model.description }}</span>
        <span class="flex flex-wrap items-center gap-x-3 gap-y-1 text-caption text-fg-3">
          <span>{{ KIND_LABEL[model.kind] }}</span>
          <span v-if="model.upstreamModel && model.upstreamModel !== model.id">Sent as <span class="font-mono">{{ model.upstreamModel }}</span></span>
          <span v-if="model.contextWindow">{{ formatNumber(model.contextWindow) }} tokens</span>
          <template v-if="price">
            <span v-if="price.inputPerMillionUsd || price.outputPerMillionUsd">{{ formatUsd(price.inputPerMillionUsd) }} in / {{ formatUsd(price.outputPerMillionUsd) }} out per 1M</span>
            <span v-if="price.audioPerMinuteUsd">{{ formatUsd(price.audioPerMinuteUsd) }} per audio min</span>
            <span v-if="price.perPageUsd">{{ formatUsd(price.perPageUsd) }} per page</span>
            <span v-if="price.perMegapixelUsd">{{ formatUsd(price.perMegapixelUsd) }} per MP</span>
          </template>
          <span v-else>{{ !model.alreadyAdded && hasPrice ? 'Price entered' : 'No price' }}</span>
          <span v-if="model.residency && !model.alreadyAdded">{{ RESIDENCY[model.residency].glyph }} {{ RESIDENCY[model.residency].label }} (from the {{ list.provider?.type === 'AmazonBedrock' ? 'inference profile' : 'deployment type' }})</span>
          <span v-if="suggestedFrom" :title="suggestedFrom">{{ suggestedFrom.split(':')[0] }}<span class="sr-only">: {{ suggestedFrom }}</span></span>
          <UiBadge v-for="f in features" :key="f" tone="neutral" :label="featureLabel(f)" />
          <UiBadge v-if="retiring" :tone="retiring.tone" :label="retiring.label" />
          <UiBadge v-if="model.alreadyAdded" tone="neutral" label="Already added" />
          <span v-if="sharedWith.length">
            Also offered by {{ sharedWith.join(', ') }}: clients call <span class="font-mono">{{ list.provider!.name }}/{{ model.id }}</span>
          </span>
          <label v-if="selected" class="flex min-h-6 items-center gap-1.5 text-fg-2">
            <input type="checkbox" :checked="list.startsOn(model)" @change="list.setStartsOn(model, ($event.target as HTMLInputElement).checked)" />
            Switched on when added<span class="sr-only">: {{ model.id }}</span>
          </label>
          <span v-if="selected && !hasPrice" class="text-warn">{{ NO_PRICE }}</span>
          <template v-if="pending">
            <span v-if="pending.features.length" class="text-accent-ink">New from provider: {{ pending.features.map(featureLabel).join(', ') }}</span>
            <span v-if="pending.baseModel" class="text-accent-ink">Base model: <span class="font-mono">{{ pending.baseModel }}</span></span>
            <span v-if="pending.publisher" class="text-accent-ink">Publisher: {{ pending.publisher }}</span>
            <span v-if="pending.description" class="text-accent-ink">New description</span>
          </template>
        </span>
      </span>
      <UiButton v-if="pending" size="sm" :loading="updating" @click="emit('update')">
        Update<span class="sr-only"> {{ model.id }} from provider</span>
      </UiButton>
      <UiButton size="sm" icon="edit" :aria-expanded="editing" @click="list.toggleEditor(model)">
        Edit<span class="sr-only"> {{ model.id }}</span>
      </UiButton>
    </div>
    <DiscoveredModelEditor v-if="editing" :model="model" :list="list" :suggested-from="suggestedFrom" :updating="updating" />
  </li>
</template>
