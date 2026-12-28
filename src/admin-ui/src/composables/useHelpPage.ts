import { computed, watch } from 'vue'
import { useRouter, type RouteLocationRaw } from 'vue-router'
import { api } from '@/api'
import { parseDocument, type DocumentBlock } from '@/components/ui/markdown'
import { useAuthStore } from '@/stores/auth'
import { useHelpStore } from '@/stores/help'
import { useLoadable } from '@/stores/loadable'
import { helpImage, helpTarget, stripFrontMatter } from '@/utils/help'

/**
 * The page of the handbook at `path`, read again when the path changes. The admin API has the files, so Help works when
 * the gateway does not. Without `consoleLinks` a link to a page of the console is only its text.
 */
export function useHelpPage(path: () => string, { consoleLinks = true } = {}) {
  const router = useRouter()
  const auth = useAuthStore()
  const help = useHelpStore()
  const page = useLoadable<{ path: string; blocks: DocumentBlock[] } | null>(null)

  const files = computed(() => help.index?.files ?? [])
  const file = computed(() => files.value.find((f) => f.title && f.path === path()) ?? null)
  /** The page's text without its title; empty while it loads. */
  const blocks = computed(() => (page.data.value && page.data.value.path === file.value?.path ? page.data.value.blocks : []))
  const sections = computed(() => blocks.value.flatMap((b) => (b.t === 'heading' && b.level === 2 ? [{ id: b.id, text: b.text }] : [])))

  async function load(): Promise<void> {
    const open = file.value
    if (!open) return
    await page.run(async () => {
      const all = parseDocument(stripFrontMatter(await api.handbook.page(open.path)))
      const title = all.findIndex((b) => b.t === 'heading' && b.level === 1)
      return { path: open.path, blocks: all.filter((_, i) => i !== title) }
    })
  }
  void help.loadIndex()
  watch(() => file.value?.path, load, { immediate: true })

  /** A page of the console is a link only for those who may open it. */
  function consolePage(address: string): { to: RouteLocationRaw } | null {
    const to = router.resolve(address)
    return !consoleLinks || to.name === 'not-found' || to.meta.public || !auth.canOpen(to.meta) ? null : { to }
  }
  function resolveLink(href: string) {
    const target = file.value && helpTarget(href, file.value, files.value)
    if (!target) return null
    return target.t === 'console' ? consolePage(target.path) : target
  }
  const resolveImage = (src: string) => file.value && helpImage(src, file.value, files.value)

  return { files, file, blocks, sections, loading: page.loading, error: page.error, load, resolveLink, resolveImage }
}
