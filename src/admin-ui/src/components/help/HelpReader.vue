<script setup lang="ts">
import { computed, ref, useId, watch } from 'vue'
import { useRouter } from 'vue-router'
import AsyncState from '@/components/ui/AsyncState.vue'
import MarkdownDocument from '@/components/ui/MarkdownDocument.vue'
import { headingSlug } from '@/components/ui/markdown'
import { useHelpPage } from '@/composables/useHelpPage'
import { useHelpStore } from '@/stores/help'
import { HELP_ROUTE, pagePathOf, type HelpPlace } from '@/utils/help'
import { HELP } from '@/utils/labels'
import HelpContents from './HelpContents.vue'
import HelpSearch from './HelpSearch.vue'
import HelpSections from './HelpSections.vue'

/**
 * Help beside what someone is doing: in the panel, or over a form in its drawer. It scrolls by itself, and its links to
 * other help pages stay in it (`move`), except when they are opened in a new tab. In a form (`inForm`) nothing leads away from the form.
 */
const props = defineProps<{ place: HelpPlace; inForm?: boolean }>()
const emit = defineEmits<{ (e: 'move', path: string, anchor?: string): void }>()
const router = useRouter()
const help = useHelpStore()
const { files, file, blocks, sections, loading, error, load, resolveLink, resolveImage } = useHelpPage(() => props.place.path, { consoleLinks: !props.inForm })

const prefix = `${useId()}-`
const root = ref<HTMLElement | null>(null)
const heading = ref<HTMLElement | null>(null)
const ready = computed(() => help.loaded && (!file.value || blocks.value.length > 0))

/** The section to open at: the one about the field, else the one asked for. */
function section(): HTMLElement | null {
  const wanted = [...(props.place.labels ?? []).map(headingSlug), props.place.anchor]
  return wanted.reduce<HTMLElement | null>((found, id) => found ?? (id ? document.getElementById(prefix + id) : null), null)
}

watch([() => props.place, ready], () => {
  if (!ready.value || !root.value) return
  const target = section()
  if (target) target.scrollIntoView({ block: 'start' })
  else root.value.scrollTop = 0
  const focused = target ?? heading.value
  if (!props.place.focus || !focused) return
  focused.setAttribute('tabindex', '-1')
  focused.focus({ preventScroll: true })
}, { flush: 'post', immediate: true })

function onClick(event: MouseEvent): void {
  const link = event.target instanceof Element ? event.target.closest('a') : null
  if (!link || link.target || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return
  const to = router.resolve(link.getAttribute('href') ?? '')
  if (to.name !== HELP_ROUTE) return
  event.preventDefault()
  emit('move', pagePathOf(to.params.page), to.hash ? decodeURIComponent(to.hash.slice(1)) : undefined)
}
</script>

<template>
  <!-- Before the links' own handlers, which leave a click alone that is already handled. The links are the keyboard's way. -->
  <!-- eslint-disable-next-line vuejs-accessibility/click-events-have-key-events, vuejs-accessibility/no-static-element-interactions -->
  <div ref="root" class="h-full overflow-y-auto overscroll-contain px-6 py-5 [--heading-offset:12px]" data-test="help-reader" @click.capture="onClick">
    <AsyncState :loading="help.loading" :error="help.error" :empty="!help.loaded" @retry="help.loadIndex">
      <p v-if="!files.length" class="text-fg-2">{{ HELP.unavailable }}</p>
      <template v-else>
        <HelpSearch :path="place.path" />
        <h3 ref="heading" class="mb-3 text-title-2 outline-none">{{ file?.title ?? HELP.contents }}</h3>
        <template v-if="!file">
          <p v-if="place.path" class="mb-5 text-fg-2" data-test="help-unknown">{{ HELP.unknownPage }}</p>
          <HelpContents narrow :files="files" />
        </template>
        <AsyncState v-else :loading="loading" :error="error" :empty="!blocks.length" @retry="load">
          <HelpSections v-if="sections.length > 1" narrow :path="file.path" :sections="sections" class="mb-5" />
          <MarkdownDocument :blocks="blocks" :resolve-link="resolveLink" :resolve-image="resolveImage" :id-prefix="prefix" :heading-shift="2" />
        </AsyncState>
      </template>
    </AsyncState>
  </div>
</template>
