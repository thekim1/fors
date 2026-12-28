/**
 * The Markdown subset the console shows, parsed into a small tree that is rendered as VNodes (MarkdownDocument), never as
 * HTML: bold, italic, code, links, images, lists, tables, quotes and rules. Raw HTML stays text, except an empty
 * `<a id="…"></a>`, which is an anchor. Where a link or an image leads is the renderer's to decide.
 */

export type Inline =
  | { t: 'text'; v: string }
  | { t: 'code'; v: string }
  | { t: 'strong'; c: Inline[] }
  | { t: 'em'; c: Inline[] }
  | { t: 'link'; label: string; href: string; image: boolean }
  | { t: 'anchor'; id: string }

export type Align = 'left' | 'center' | 'right' | null

/** An item's first paragraph, and what is indented under it. */
export interface ListItem {
  content: Inline[]
  children: DocumentBlock[]
}

export type DocumentBlock =
  | { t: 'paragraph'; c: Inline[] }
  | { t: 'pre'; v: string }
  | { t: 'list'; ordered: boolean; start: number; items: ListItem[] }
  | { t: 'table'; align: Align[]; head: Inline[][]; rows: Inline[][][] }
  | { t: 'quote'; blocks: DocumentBlock[] }
  | { t: 'heading'; level: number; c: Inline[]; text: string; id: string }
  | { t: 'rule' }

// ---------- Inline ----------

const PUNCTUATION = /[!-/:-@[-`{-~]/
const WORD = /[\p{L}\p{N}]/u
const ANCHOR = /^<a id="([\w-]+)"><\/a>/
const AUTOLINK = /^<(https?:\/\/[^\s<>]+)>/

function closing(text: string, from: number, marker: string): number {
  let i = from
  while ((i = text.indexOf(marker, i)) >= 0) {
    if (text[i - 1] === '\\') i += marker.length
    // `**` inside a `*` span is not its closing marker.
    else if (marker.length === 1 && text[i + 1] === marker) i += 2
    else return i
  }
  return -1
}

/** `[label](target)` at `at` (the `[`): the label, the target and where it ends; null when it is not one. */
function linkAt(text: string, at: number): { label: string; href: string; end: number } | null {
  const close = text.indexOf(']', at + 1)
  if (close < 0 || text[close + 1] !== '(') return null
  const label = text.slice(at + 1, close)
  const end = text.indexOf(')', close + 2)
  const href = text.slice(close + 2, end).trim()
  return label.includes('[') || end < 0 || !href || /\s/.test(href) ? null : { label, href, end: end + 1 }
}

export function parseInline(text: string): Inline[] {
  const out: Inline[] = []
  let buffer = ''
  let i = 0
  const add = (node: Inline, end: number) => {
    if (buffer) out.push({ t: 'text', v: buffer })
    buffer = ''
    out.push(node)
    i = end
  }
  while (i < text.length) {
    const c = text[i]!
    if (c === '\\' && PUNCTUATION.test(text[i + 1] ?? '')) {
      buffer += text[i + 1]
      i += 2
      continue
    }
    if (c === '`') {
      const mark = /^`+/.exec(text.slice(i))![0]
      const end = text.indexOf(mark, i + mark.length)
      if (end > i) {
        const code = text.slice(i + mark.length, end)
        add({ t: 'code', v: mark.length > 1 ? code.trim() : code }, end + mark.length)
        continue
      }
    }
    if (c === '<') {
      const anchor = ANCHOR.exec(text.slice(i))
      const link = AUTOLINK.exec(text.slice(i))
      if (anchor) add({ t: 'anchor', id: anchor[1]! }, i + anchor[0].length)
      else if (link) add({ t: 'link', label: '', href: link[1]!, image: false }, i + link[0].length)
      if (anchor || link) continue
    }
    if (c === '[' || (c === '!' && text[i + 1] === '[')) {
      const image = c === '!'
      const link = linkAt(text, image ? i + 1 : i)
      if (link) {
        add({ t: 'link', label: link.label, href: link.href, image }, link.end)
        continue
      }
    }
    if (c === '*' || c === '_') {
      const marker = text[i + 1] === c ? c + c : c
      const from = i + marker.length
      // `_` only at word edges, so snake_case names stay as written.
      const end = c === '_' && WORD.test(text[i - 1] ?? '') ? -1 : closing(text, from, marker)
      if (end > from && text[from] !== ' ' && text[end - 1] !== ' ' && (c === '*' || !WORD.test(text[end + marker.length] ?? ''))) {
        add({ t: marker.length === 2 ? 'strong' : 'em', c: parseInline(text.slice(from, end)) }, end + marker.length)
        continue
      }
    }
    buffer += c
    i++
  }
  if (buffer) out.push({ t: 'text', v: buffer })
  return out
}

/** Inline nodes as plain text. */
export function inlineText(nodes: Inline[]): string {
  return nodes.map((n) => {
    switch (n.t) {
      case 'text': case 'code': return n.v
      case 'link': return n.label ? inlineText(parseInline(n.label)) : n.href
      case 'anchor': return ''
      case 'strong': case 'em': return inlineText(n.c)
    }
  }).join('')
}

// ---------- Blocks ----------

const LIST_ITEM = /^( *)([-*+]|\d{1,9}[.)])( +)(.*)$/
const TABLE_RULE = /^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$/
const FENCE = /^( *)(```|~~~)/
const HEADING = /^\s{0,3}(#{1,6})\s+(.*?)\s*#*\s*$/
const QUOTE = /^\s{0,3}>\s?(.*)$/
const RULE = /^\s{0,3}([-*_])(\s*\1){2,}\s*$/

const blank = (line: string | undefined) => !line?.trim()
const indentOf = (line: string) => line.length - line.trimStart().length
const dedent = (line: string, by: number) => line.slice(Math.min(indentOf(line), by))

function cells(line: string): string[] {
  let row = line.trim()
  if (row.startsWith('|')) row = row.slice(1)
  if (row.endsWith('|') && !row.endsWith('\\|')) row = row.slice(0, -1)
  return row.split(/(?<!\\)\|/).map((cell) => cell.trim().replace(/\\\|/g, '|'))
}

function alignOf(cell: string): Align {
  const left = cell.startsWith(':')
  const right = cell.endsWith(':')
  return left && right ? 'center' : right ? 'right' : left ? 'left' : null
}

const isTableRow = (line: string) => line.trim().startsWith('|') || (line.includes('|') && line.trim().length > 1)

/** A page's blocks. Each heading's `id` is its `headingSlug`, with `-1`, `-2` … after the first of the same slug. */
export function parseDocument(source: string): DocumentBlock[] {
  return parseBlocks(source.replace(/\r\n?/g, '\n').split('\n'), new Map())
}

/**
 * A heading's anchor as GitHub makes it: tags and link targets out, backticks and asterisks out, lower case, every
 * character but letters, digits, spaces, hyphens and underscores out, then each space a hyphen.
 */
export function headingSlug(text: string): string {
  return text
    .replace(/<[^>]+>/g, '')
    .replace(/\[([^\]]*)\]\([^)]*\)/g, '$1')
    .replace(/[`*]/g, '')
    .toLowerCase()
    .replace(/[^\p{L}\p{N} _-]/gu, '')
    .trim()
    .replace(/ /g, '-')
}

/** The end of the fenced block that starts at `from`: the line after its closing fence. */
function fenceEnd(lines: string[], from: number): number {
  const mark = FENCE.exec(lines[from]!)![2]!
  let i = from + 1
  while (i < lines.length && !lines[i]!.trim().startsWith(mark)) i++
  return Math.min(i + 1, lines.length)
}

/** The list that starts at `from`, and the line after it. */
function parseList(lines: string[], from: number, slugs: Map<string, number>): { block: DocumentBlock; end: number } {
  const [, indent, marker] = LIST_ITEM.exec(lines[from]!)!
  const base = indent!.length
  const kind = marker!.slice(-1)
  const items: ListItem[] = []
  let i = from
  let ended = false
  while (i < lines.length && !ended) {
    const start = LIST_ITEM.exec(lines[i]!)
    if (!start || start[1]!.length > base || start[2]!.slice(-1) !== kind) break
    const text = start[1]!.length + start[2]!.length + start[3]!.length
    const own = [start[4]!]
    i++
    while (i < lines.length) {
      const line = lines[i]!
      const inside = indentOf(line) > base
      if (blank(line)) {
        let next = i
        while (next < lines.length && blank(lines[next])) next++
        if (next < lines.length && indentOf(lines[next]!) > base) own.push('')
        else ended = next >= lines.length || !LIST_ITEM.test(lines[next]!)
        i = next
        if (ended) break
      } else if (inside && FENCE.test(line)) {
        const end = fenceEnd(lines, i)
        own.push(...lines.slice(i, end).map((l) => dedent(l, text)))
        i = end
      } else if (inside || (!blank(own.at(-1)) && !LIST_ITEM.test(line) && !startsBlock(lines, i))) {
        own.push(dedent(line, text))
        i++
      } else break
    }
    let content = 1
    while (content < own.length && !blank(own[content]) && !startsBlock(own, content)) content++
    items.push({ content: parseInline(own.slice(0, content).map((l) => l.trim()).join(' ')), children: parseBlocks(own.slice(content), slugs) })
  }
  const ordered = marker!.length > 1
  return { block: { t: 'list', ordered, start: ordered ? Number.parseInt(marker!, 10) : 1, items }, end: i }
}

const isTable = (lines: string[], i: number) => isTableRow(lines[i]!) && !blank(lines[i + 1]) && TABLE_RULE.test(lines[i + 1]!) && lines[i + 1]!.includes('|')

/** Whether a line ends the paragraph above it. A number in the middle of a sentence may land first on a line, so only 1 starts a list there. */
function startsBlock(lines: string[], i: number): boolean {
  const line = lines[i]!
  const item = LIST_ITEM.exec(line)
  return FENCE.test(line) || RULE.test(line) || QUOTE.test(line) || HEADING.test(line) || isTable(lines, i) || (!!item && /^(\D|1\D)/.test(item[2]!))
}

function parseBlocks(lines: string[], slugs: Map<string, number>): DocumentBlock[] {
  const blocks: DocumentBlock[] = []
  let i = 0
  while (i < lines.length) {
    const line = lines[i]!
    const heading = HEADING.exec(line)
    if (blank(line)) i++
    else if (FENCE.test(line)) {
      const end = fenceEnd(lines, i)
      const closed = end - 1 > i && lines[end - 1]!.trim().startsWith(FENCE.exec(line)![2]!)
      blocks.push({ t: 'pre', v: lines.slice(i + 1, closed ? end - 1 : end).map((l) => dedent(l, indentOf(line))).join('\n') })
      i = end
    } else if (isTable(lines, i)) {
      const head = cells(line)
      const align = cells(lines[i + 1]!).map(alignOf)
      const rows: Inline[][][] = []
      for (i += 2; i < lines.length && !blank(lines[i]) && isTableRow(lines[i]!); i++) {
        const row = cells(lines[i]!)
        rows.push(head.map((_, c) => parseInline(row[c] ?? '')))
      }
      blocks.push({ t: 'table', align: head.map((_, c) => align[c] ?? null), head: head.map(parseInline), rows })
    } else if (RULE.test(line)) {
      blocks.push({ t: 'rule' })
      i++
    } else if (QUOTE.test(line)) {
      const body: string[] = []
      while (i < lines.length && QUOTE.test(lines[i]!)) body.push(QUOTE.exec(lines[i++]!)![1]!)
      blocks.push({ t: 'quote', blocks: parseBlocks(body, slugs) })
    } else if (LIST_ITEM.test(line)) {
      const list = parseList(lines, i, slugs)
      blocks.push(list.block)
      i = list.end
    } else if (heading) {
      const c = parseInline(heading[2]!)
      const slug = headingSlug(heading[2]!)
      const seen = slugs.get(slug) ?? 0
      slugs.set(slug, seen + 1)
      blocks.push({ t: 'heading', level: heading[1]!.length, c, text: inlineText(c), id: seen ? `${slug}-${seen}` : slug })
      i++
    } else {
      // Joined before it is read: a link or a bold text may go on on the next line.
      let text = line.trim()
      for (i++; i < lines.length && !blank(lines[i]) && !startsBlock(lines, i); i++) text += ` ${lines[i]!.trim()}`
      blocks.push({ t: 'paragraph', c: parseInline(text) })
    }
  }
  return blocks
}
