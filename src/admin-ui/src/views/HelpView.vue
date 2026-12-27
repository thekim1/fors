<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { RouterLink, useRoute, useRouter, type RouteLocationRaw } from 'vue-router'
import { api } from '@/api'
import type { HandbookIndex } from '@/api/types'
import HelpContents from '@/components/help/HelpContents.vue'
import HelpSearch from '@/components/help/HelpSearch.vue'
import PageBreadcrumb from '@/components/layout/PageBreadcrumb.vue'
import AsyncState from '@/components/ui/AsyncState.vue'
import MarkdownDocument from '@/components/ui/MarkdownDocument.vue'
import PageHeader from '@/components/ui/PageHeader.vue'
import UiButton from '@/components/ui/UiButton.vue'
import { parseDocument, type DocumentBlock } from '@/components/ui/markdown'
import { focusPageHeading } from '@/router'
import { useAuthStore } from '@/stores/auth'
import { useLoadable } from '@/stores/loadable'
import { HELP_ROUTE, helpImage, helpLocation, helpTarget, pagePathOf, stripFrontMatter } from '@/utils/help'
import { HELP } from '@/utils/labels'

/** Help: `/help` lists the handbook's pages, `/help/<page>` shows one. The admin API has the files, so Help works when the gateway does not. */
const route = useRoute()
const router = useRouter()
const auth = useAuthStore()
const index = useLoadable<HandbookIndex | null>(null)
const page = useLoadable<{ path: string; blocks: DocumentBlock[] } | null>(null)

const files = computed(() => index.data.value?.files ?? [])
const path = computed(() => pagePathOf(route.params.page))
const file = computed(() => files.value.find((f) => f.title && f.path === path.value) ?? null)
const title = computed(() => file.value?.title ?? HELP.title)
/** The open page's text; empty while another one loads. */
const blocks = computed(() => (page.data.value && page.data.value.path === file.value?.path ? page.data.value.blocks : []))
const sections = computed(() => blocks.value.flatMap((b) => (b.t === 'heading' && b.level === 2 ? [{ id: b.id, text: b.text }] : [])))
const sectionsOpen = ref(false)

const loadIndex = () => index.run(() => api.handbook.index())
async function loadPage(): Promise<void> {
  const open = file.value
  sectionsOpen.value = false
  if (!open) return
  await page.run(async () => {
    const all = parseDocument(stripFrontMatter(await api.handbook.page(open.path)))
    // The page's own title is the page heading.
    const own = all.findIndex((b) => b.t === 'heading' && b.level === 1)
    return { path: open.path, blocks: all.filter((_, i) => i !== own) }
  })
}
void loadIndex()
watch(file, loadPage)
// The router names every page of Help "Help", also after a move to a section.
watch([title, () => route.fullPath], () => {
  if (file.value) document.title = `${title.value} · ${HELP.title} · Fors`
})
// Within Help the router leaves the focus to this page.
watch(path, () => {
  if (!route.hash) focusPageHeading()
})

/** A page of the console is a link only for those who may open it. */
function consolePage(address: string): { to: RouteLocationRaw } | null {
  const to = router.resolve(address)
  return to.name === 'not-found' || to.meta.public || !auth.canOpen(to.meta) ? null : { to }
}
function resolveLink(href: string) {
  const target = file.value && helpTarget(href, file.value, files.value)
  if (!target) return null
  return target.t === 'console' ? consolePage(target.path) : target
}
const resolveImage = (src: string) => file.value && helpImage(src, file.value, files.value)
</script>

<template>
  <PageBreadcrumb v-if="path" :items="[{ label: HELP.title, to: { name: HELP_ROUTE } }]" />
  <PageHeader :title="title" :description="path ? undefined : HELP.description" />
  <AsyncState :loading="index.loading.value" :error="index.error.value" :empty="!index.loaded.value" @retry="loadIndex">
    <p v-if="!files.length" class="max-w-[680px] rounded-card bg-sunken p-5 text-fg-2">{{ HELP.unavailable }}</p>
    <template v-else>
      <HelpSearch />
      <template v-if="!file">
        <p v-if="path" class="mb-6 max-w-[680px] rounded-card bg-sunken p-5 text-fg-2" data-test="help-unknown">{{ HELP.unknownPage }}</p>
        <HelpContents :files="files" />
      </template>
      <AsyncState v-else :loading="page.loading.value" :error="page.error.value" :empty="!blocks.length" @retry="loadPage">
        <div class="grid grid-cols-[minmax(0,1fr)] gap-6 lg:grid-cols-[minmax(0,72ch)_240px] lg:items-start lg:gap-10">
          <nav v-if="sections.length > 1" aria-labelledby="help-sections" class="rounded-card bg-sunken p-4 lg:sticky lg:top-20 lg:order-2" data-test="help-sections">
            <div class="flex items-center justify-between gap-2">
              <h2 id="help-sections" class="text-small font-semibold text-fg-2">{{ HELP.sections }}</h2>
              <!-- Folded where it is above the text, so that a long page's list does not push the text off the screen. -->
              <UiButton size="sm" class="lg:hidden" :aria-expanded="sectionsOpen" aria-controls="help-section-list" @click="sectionsOpen = !sectionsOpen">
                {{ sectionsOpen ? HELP.hideSections : HELP.showSections(sections.length) }}
              </UiButton>
            </div>
            <ul id="help-section-list" class="mt-2 grid gap-0.5 text-small lg:max-h-[70vh] lg:overflow-y-auto" :class="{ 'max-lg:hidden': !sectionsOpen }">
              <li v-for="s in sections" :key="s.id">
                <RouterLink :to="helpLocation(file.path, s.id)" class="inline-flex min-h-6 items-center underline-offset-2 hover:underline max-md:min-h-11">{{ s.text }}</RouterLink>
              </li>
            </ul>
          </nav>
          <article class="min-w-0"><MarkdownDocument :blocks="blocks" :resolve-link="resolveLink" :resolve-image="resolveImage" /></article>
        </div>
      </AsyncState>
      <footer class="mt-10 border-t border-border pt-4 text-small text-fg-3">{{ HELP.version(index.data.value?.version ?? '') }}</footer>
    </template>
  </AsyncState>
</template>
