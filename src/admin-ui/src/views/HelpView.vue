<script setup lang="ts">
import { computed, watch } from 'vue'
import { useRoute } from 'vue-router'
import HelpContents from '@/components/help/HelpContents.vue'
import HelpSearch from '@/components/help/HelpSearch.vue'
import HelpSections from '@/components/help/HelpSections.vue'
import PageBreadcrumb from '@/components/layout/PageBreadcrumb.vue'
import AsyncState from '@/components/ui/AsyncState.vue'
import MarkdownDocument from '@/components/ui/MarkdownDocument.vue'
import PageHeader from '@/components/ui/PageHeader.vue'
import { useHelpPage } from '@/composables/useHelpPage'
import { focusPageHeading } from '@/router'
import { useHelpStore } from '@/stores/help'
import { HELP_ROUTE, pagePathOf } from '@/utils/help'
import { HELP } from '@/utils/labels'

/** Help as a page: `/help` lists the handbook's pages, `/help/<page>` shows one. The panel (HelpPanel) shows the same beside other pages. */
const route = useRoute()
const help = useHelpStore()
const path = computed(() => pagePathOf(route.params.page))
const { files, file, blocks, sections, loading, error, load, resolveLink, resolveImage } = useHelpPage(() => path.value)
const title = computed(() => file.value?.title ?? HELP.title)

// The router names every page of Help "Help", also after a move to a section.
watch([title, () => route.fullPath], () => {
  if (file.value) document.title = `${title.value} · ${HELP.title} · Fors`
})
// Within Help the router leaves the focus to this page.
watch(path, () => {
  if (!route.hash) focusPageHeading()
})
</script>

<template>
  <PageBreadcrumb v-if="path" :items="[{ label: HELP.title, to: { name: HELP_ROUTE } }]" />
  <PageHeader :title="title" :description="path ? undefined : HELP.description" />
  <AsyncState :loading="help.loading" :error="help.error" :empty="!help.loaded" @retry="help.loadIndex">
    <p v-if="!files.length" class="max-w-[680px] rounded-card bg-sunken p-5 text-fg-2">{{ HELP.unavailable }}</p>
    <template v-else>
      <HelpSearch class="max-w-[680px]" :path="path" />
      <template v-if="!file">
        <p v-if="path" class="mb-6 max-w-[680px] rounded-card bg-sunken p-5 text-fg-2" data-test="help-unknown">{{ HELP.unknownPage }}</p>
        <HelpContents :files="files" />
      </template>
      <AsyncState v-else :loading="loading" :error="error" :empty="!blocks.length" @retry="load">
        <div class="grid grid-cols-[minmax(0,1fr)] gap-6 lg:grid-cols-[minmax(0,72ch)_240px] lg:items-start lg:gap-10">
          <HelpSections v-if="sections.length > 1" :path="file.path" :sections="sections" class="lg:sticky lg:top-20 lg:order-2" />
          <article class="min-w-0"><MarkdownDocument :blocks="blocks" :resolve-link="resolveLink" :resolve-image="resolveImage" /></article>
        </div>
      </AsyncState>
      <footer class="mt-10 border-t border-border pt-4 text-small text-fg-3">{{ HELP.version(help.index?.version ?? '') }}</footer>
    </template>
  </AsyncState>
</template>
