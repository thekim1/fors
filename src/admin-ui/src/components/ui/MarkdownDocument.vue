<script setup lang="ts">
import { h, type FunctionalComponent, type VNode, type VNodeChild } from 'vue'
import { RouterLink, type RouteLocationRaw } from 'vue-router'
import { COMMON } from '@/utils/labels'
import { parseInline, type DocumentBlock, type Inline } from './markdown'

/**
 * Markdown (`parseDocument`) as text to read, rendered as VNodes, never as HTML. The page says where a link leads
 * (`resolveLink`: a place in the application, a web address, or null for the label only) and which images it has
 * (`resolveImage`: the address, or null for the image's text). Headings carry their anchors as ids, after `idPrefix` where
 * the page can have the same ids; `headingShift` puts them that many levels further down in the page's outline. A web address opens
 * in a new tab, so that nobody loses what they have open.
 */
const props = withDefaults(defineProps<{
  blocks: DocumentBlock[]
  resolveLink: (href: string) => { to: RouteLocationRaw } | { href: string } | null
  resolveImage: (src: string) => string | null
  idPrefix?: string
  headingShift?: number
}>(), { idPrefix: '', headingShift: 0 })

const LINK = 'underline underline-offset-2'

function link(label: string, href: string, image: boolean): VNodeChild {
  if (image) {
    const src = props.resolveImage(href)
    return src ? h('img', { src, alt: label, loading: 'lazy', class: 'my-2 inline-block h-auto max-w-full rounded-control' }) : label
  }
  const text = label ? inline(parseInline(label)) : href
  const target = props.resolveLink(href)
  if (!target) return text
  return 'to' in target
    ? h(RouterLink, { to: target.to, class: LINK }, () => text)
    : h('a', { href: target.href, target: '_blank', rel: 'noopener noreferrer', class: LINK }, [text, h('span', { class: 'sr-only' }, ` ${COMMON.newTab}`)])
}

function inline(nodes: Inline[]): VNodeChild[] {
  return nodes.map((n) => {
    switch (n.t) {
      case 'text': return n.v
      case 'code': return h('code', { class: 'rounded-chip bg-sunken px-1 py-px font-mono text-[0.92em]' }, n.v)
      case 'strong': return h('strong', { class: 'font-semibold' }, inline(n.c))
      case 'em': return h('em', inline(n.c))
      case 'link': return link(n.label, n.href, n.image)
      case 'anchor': return h('span', { id: props.idPrefix + n.id })
    }
  })
}

const ALIGN = { left: 'text-left', center: 'text-center', right: 'text-right' } as const
// The page's title is its h1, so a heading in the text is h2 at least.
const HEADING_CLASS: Record<number, string> = {
  2: 'mt-10 mb-3 text-title-3', 3: 'mt-7 mb-2 text-heading', 4: 'mt-5 mb-2 font-semibold', 5: 'mt-4 mb-1 font-semibold', 6: 'mt-4 mb-1 font-semibold',
}

function block(b: DocumentBlock): VNode {
  switch (b.t) {
    case 'heading': {
      const level = Math.min(Math.max(b.level, 2), 6)
      // The margin keeps a heading that is jumped to clear of the top bar; a panel has none and sets its own.
      return h(`h${Math.min(level + props.headingShift, 6)}`, { id: props.idPrefix + b.id, class: ['scroll-mt-(--heading-offset,80px) first:mt-0', HEADING_CLASS[level]] }, inline(b.c))
    }
    case 'paragraph':
      return h('p', { class: 'my-3 first:mt-0 last:mb-0' }, inline(b.c))
    case 'pre':
      // A long line scrolls inside the block, never the page; focusable, so that the keyboard can scroll it.
      return h('pre', { class: 'my-3 overflow-x-auto rounded-control bg-sunken p-3 font-mono text-small first:mt-0 last:mb-0', tabindex: 0 }, h('code', b.v))
    case 'list':
      return h(
        b.ordered ? 'ol' : 'ul',
        { class: ['my-3 grid grid-cols-[minmax(0,1fr)] gap-1.5 pl-6 first:mt-0 last:mb-0', b.ordered ? 'list-decimal' : 'list-disc'], start: b.ordered && b.start !== 1 ? b.start : undefined },
        b.items.map((item) => h('li', { class: 'pl-0.5' }, [...inline(item.content), ...item.children.map(block)])),
      )
    case 'table':
      return h('div', { class: 'my-4 overflow-x-auto first:mt-0 last:mb-0', tabindex: 0 }, h('table', { class: 'w-auto min-w-full text-small' }, [
        h('thead', h('tr', b.head.map((cell, c) => h('th', { scope: 'col', class: ['border-b border-border-strong px-2 py-1.5 align-bottom font-semibold first:pl-0', ALIGN[b.align[c] ?? 'left']] }, inline(cell))))),
        h('tbody', b.rows.map((row) => h('tr', row.map((cell, c) => h('td', { class: ['border-b border-border px-2 py-1.5 align-top first:pl-0', ALIGN[b.align[c] ?? 'left']] }, inline(cell)))))),
      ]))
    case 'quote':
      return h('blockquote', { class: 'my-3 border-l-2 border-border-strong pl-4 text-fg-2 first:mt-0 last:mb-0' }, b.blocks.map(block))
    case 'rule':
      return h('hr', { class: 'my-6 border-border' })
  }
}

const Blocks: FunctionalComponent<{ blocks: DocumentBlock[] }> = (p) => p.blocks.map(block)
Blocks.props = ['blocks']
</script>

<template>
  <!-- 24 px lines: a link in a sentence that wraps keeps 24 px to the link on the line under it (WCAG 2.5.8). -->
  <div class="min-w-0 break-words leading-6" data-test="markdown"><Blocks :blocks="blocks" /></div>
</template>
