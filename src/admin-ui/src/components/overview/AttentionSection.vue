<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import { api } from '@/api'
import type { AttentionItem } from '@/api/types'
import { useLoadable } from '@/stores/loadable'
import { attentionView } from '@/utils/attention'
import AttentionCard from '@/components/ui/AttentionCard.vue'
import InlineError from '@/components/ui/InlineError.vue'
import UiButton from '@/components/ui/UiButton.vue'

/** The Overview's *Needs attention*: the most severe items, and the rest behind a button that says how many there are. */
const SHOWN = 3

const router = useRouter()
const { data: items, error, loading, run } = useLoadable<AttentionItem[]>([])
const all = ref(false)
const load = () => run(() => api.attention.list())
onMounted(load)

const views = computed(() => items.value.map(attentionView))
const visible = computed(() => (all.value ? views.value : views.value.slice(0, SHOWN)))
</script>

<template>
  <section v-if="items.length > 0 || error" aria-labelledby="attention-h" class="mb-8">
    <h2 id="attention-h" class="mb-3 text-heading">Needs attention</h2>
    <div v-if="error" class="flex flex-wrap items-center gap-3">
      <InlineError message="What needs attention could not be loaded." />
      <UiButton size="sm" :loading="loading" @click="load">Try again</UiButton>
    </div>
    <template v-else>
      <div id="attention-items" class="grid gap-3 [grid-template-columns:repeat(auto-fill,minmax(min(260px,100%),1fr))]">
        <AttentionCard
          v-for="view in visible"
          :key="view.key"
          :kind="view.label"
          :icon="view.icon"
          :tone="view.tone"
          :title="view.title"
          :body="view.body"
          :action="view.action"
          @action="router.push(view.to)"
        />
      </div>
      <UiButton v-if="views.length > SHOWN" size="sm" class="mt-3" :aria-expanded="all" aria-controls="attention-items" data-test="attention-all" @click="all = !all">
        {{ all ? 'Show fewer' : `Show all (${views.length})` }}
      </UiButton>
    </template>
  </section>
</template>
