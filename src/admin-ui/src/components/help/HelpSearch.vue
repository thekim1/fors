<script setup lang="ts">
import { ref, useId, watch } from 'vue'
import { RouterLink } from 'vue-router'
import { api } from '@/api'
import SearchField from '@/components/ui/SearchField.vue'
import UiButton from '@/components/ui/UiButton.vue'
import { useLatest } from '@/composables/useLatest'
import { helpLocation } from '@/utils/help'
import { HELP } from '@/utils/labels'
import { problemMessage } from '@/utils/problem'

/** Help's search, on Enter or the button. The words stay here: they are in no address, and the results go when another page (`path`) opens. */
const props = defineProps<{ path: string }>()
const id = useId()
const query = ref('')
const { data: hits, error, loading, load, clear } = useLatest((q: string) => api.handbook.search(q))

function submit(): void {
  const q = query.value.trim()
  if (q) void load(q)
}
watch(() => props.path, clear)
</script>

<template>
  <div class="mb-8">
    <form role="search" class="flex items-center gap-2" @submit.prevent="submit">
      <SearchField :id="`${id}-q`" v-model="query" :label="HELP.searchLabel" :placeholder="HELP.searchLabel" maxlength="200" enterkeyhint="search" class="min-w-0 flex-1" />
      <UiButton type="submit" :loading="loading">{{ HELP.search }}</UiButton>
    </form>
    <p class="sr-only" role="status">{{ hits ? HELP.found(hits.length) : '' }}</p>
    <p v-if="error" role="alert" class="mt-3 text-small text-danger">{{ problemMessage(error) }}</p>
    <section v-else-if="hits" class="mt-5" :aria-labelledby="`${id}-results`" data-test="help-results">
      <h2 :id="`${id}-results`" class="mb-2 text-heading">{{ HELP.results }}</h2>
      <p v-if="!hits.length" class="text-fg-2">{{ HELP.noResults }}</p>
      <ul v-else class="grid gap-3">
        <li v-for="hit in hits" :key="`${hit.path}#${hit.anchor}`" class="rounded-card bg-sunken p-3">
          <RouterLink :to="helpLocation(hit.path, hit.anchor)" class="font-medium underline underline-offset-2">{{ hit.anchor ? `${hit.title}: ${hit.section}` : hit.title }}</RouterLink>
          <p class="mt-1 text-small text-fg-2">{{ hit.excerpt }}</p>
        </li>
      </ul>
    </section>
  </div>
</template>
