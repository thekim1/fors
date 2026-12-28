import { describe, expect, it } from 'vitest'
import { headingSlug, inlineText, parseDocument, parseInline, type DocumentBlock } from './markdown'

/** The blocks in short: `p:text`, `h2#id`, `ol(item[children])`. */
function outline(blocks: DocumentBlock[]): string[] {
  return blocks.map((b) => {
    switch (b.t) {
      case 'paragraph': return `p:${inlineText(b.c)}`
      case 'pre': return `pre:${b.v}`
      case 'heading': return `h${b.level}#${b.id}`
      case 'quote': return `quote(${outline(b.blocks).join(', ')})`
      case 'rule': return 'rule'
      case 'table': return `table:${b.head.map(inlineText).join('|')}/${b.rows.map((r) => r.map(inlineText).join('|')).join('/')}`
      case 'list': return `${b.ordered ? `ol${b.start}` : 'ul'}(${b.items.map((i) => inlineText(i.content) + (i.children.length ? `[${outline(i.children).join(', ')}]` : '')).join('; ')})`
    }
  })
}
const read = (...lines: string[]) => outline(parseDocument(lines.join('\n')))

describe('parseInline', () => {
  it('reads emphasis, code, links and images, and leaves names with underscores as they are', () => {
    expect(parseInline('**b** *i* _j_ `c*d` key_revoked [l](a.md) ![p](p.png)')).toEqual([
      { t: 'strong', c: [{ t: 'text', v: 'b' }] }, { t: 'text', v: ' ' }, { t: 'em', c: [{ t: 'text', v: 'i' }] }, { t: 'text', v: ' ' },
      { t: 'em', c: [{ t: 'text', v: 'j' }] }, { t: 'text', v: ' ' }, { t: 'code', v: 'c*d' }, { t: 'text', v: ' key_revoked ' },
      { t: 'link', label: 'l', href: 'a.md', image: false }, { t: 'text', v: ' ' }, { t: 'link', label: 'p', href: 'p.png', image: true },
    ])
  })

  it('keeps raw HTML as text, but for an empty anchor', () => {
    expect(parseInline('<b>x</b><script>y</script>')).toEqual([{ t: 'text', v: '<b>x</b><script>y</script>' }])
    expect(parseInline('<a id="settings"></a>x')).toEqual([{ t: 'anchor', id: 'settings' }, { t: 'text', v: 'x' }])
    expect(parseInline('<https://example.org/a>')).toEqual([{ t: 'link', label: '', href: 'https://example.org/a', image: false }])
  })

  it('reads code between several backticks, and an escaped mark as itself', () => {
    expect(parseInline('`` a`b `` \\*c\\*')).toEqual([{ t: 'code', v: 'a`b' }, { t: 'text', v: ' *c*' }])
    expect(parseInline('a ` b * c [d] (e)')).toEqual([{ t: 'text', v: 'a ` b * c [d] (e)' }])
  })
})

describe('parseDocument', () => {
  it('joins the lines of a paragraph before it reads links and emphasis', () => {
    const [p] = parseDocument('See [the\nrunbook](r.md) and **all\nof it**.')
    expect(p).toEqual({ t: 'paragraph', c: [
      { t: 'text', v: 'See ' }, { t: 'link', label: 'the runbook', href: 'r.md', image: false }, { t: 'text', v: ' and ' },
      { t: 'strong', c: [{ t: 'text', v: 'all of it' }] }, { t: 'text', v: '.' },
    ] })
  })

  it('keeps code and paragraphs in the step they belong to, and the numbers going', () => {
    expect(read('1. **Make** a folder:', '', '   ```bash', '   mkdir fors', '     cd fors', '   ```', '', '   Then wait.', '', '2. Start', '   it:', '   ```', '   up', '', '   down', '   ```', '3. Done')).toEqual([
      'ol1(Make a folder:[pre:mkdir fors\n  cd fors, p:Then wait.]; Start it:[pre:up\n\ndown]; Done)',
    ])
  })

  it('nests lists, and ends one at a paragraph, a heading or another kind of list', () => {
    expect(read('- a', '  - b', '    goes on', '  - c', '- d', '1. e', '', 'After', '- f', '## G')).toEqual(['ul(a[ul(b goes on; c)]; d)', 'ol1(e)', 'p:After', 'ul(f)', 'h2#g'])
    expect(read('3. c', '4. d', 'goes on')).toEqual(['ol3(c; d goes on)'])
  })

  it('takes a number that begins a line of a sentence as text', () => {
    expect(read('It came in release', '17. It was good')).toEqual(['p:It came in release 17. It was good'])
  })

  it('reads tables, quotes, rules and code', () => {
    expect(read('| A | B |', '|---|--:|', '| `x\\|y` | 2 |', '| 3 |', '', '> q', '> - r', '', '---', '~~~', '# no', '~~~')).toEqual([
      'table:A|B/x|y|2/3|', 'quote(p:q, ul(r))', 'rule', 'pre:# no',
    ])
    expect(read('```', 'never closed')).toEqual(['pre:never closed'])
  })

  it('gives a heading the anchor GitHub does, and a repeated one a number', () => {
    expect(headingSlug('Why does `key_expired` *come* [back](x.md)?')).toBe('why-does-key_expired-come-back')
    expect(read('# Över & ut', '## Related', '## Related')).toEqual(['h1#över--ut', 'h2#related', 'h2#related-1'])
  })
})
