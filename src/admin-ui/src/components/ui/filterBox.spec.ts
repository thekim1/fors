import { describe, expect, it } from 'vitest'
import { filterGroups, marked, matching, MOST_SHOWN, valueText, type BarFilter } from './filterBox'

const keys: BarFilter = {
  key: 'key', label: 'Key', plural: 'Keys', any: 'All keys',
  options: [{ value: 'a', label: 'My chat' }, { value: 'b', label: 'Chat app', hint: 'Parks · City' }, { value: 'c', label: 'Chat app', hint: 'Roads · City' }, { value: 'd', label: 'Web chat' }],
}
const models: BarFilter = { key: 'model', label: 'Model', any: 'All models', options: [{ value: 'gpt', label: 'gpt-chat' }, { value: 'emb', label: 'embed' }] }
const who: BarFilter = { key: 'who', label: 'Who', any: 'Anyone' }
const shape = (...args: Parameters<typeof filterGroups>) => filterGroups(...args).map((g) => [g.key, g.items.map((i) => i.key)])

describe('filterBox', () => {
  it('finds every word in the label or the hint, those that begin with the text first', () => {
    expect(matching(keys.options!, 'chat').map((o) => o.value)).toEqual(['b', 'c', 'a', 'd'])
    expect(matching(keys.options!, ' CHAT  roads ').map((o) => o.value)).toEqual(['c'])
    expect(matching(keys.options!, '')).toHaveLength(4)
  })

  it('lists the filters without a text, and a few matches of each with one', () => {
    expect(shape([keys, models], ' ')).toEqual([['filters', ['filter-key', 'filter-model']]])
    expect(shape([keys, models, who], 'chat')).toEqual([['key', ['key-b', 'key-c', 'key-a', 'more-key']], ['model', ['model-gpt']], ['who', ['who-text']]])
    expect(shape([keys, models], 'zzz')).toEqual([])
  })

  it("lists one filter's choices with its All first, and no more than are useful", () => {
    expect(shape([keys, models], '', models)).toEqual([['model', ['model-', 'model-gpt', 'model-emb']]])
    expect(shape([keys, models], 'emb', models)).toEqual([['model', ['model-emb']]])
    expect(shape([who], '', who)).toEqual([['who', []]])
    const many = { ...keys, options: Array.from({ length: MOST_SHOWN + 50 }, (_, n) => ({ value: `${n}`, label: `Key ${n}` })) }
    const [group] = filterGroups([many], 'key', many)
    expect([group!.items.length, group!.found]).toEqual([MOST_SHOWN, MOST_SHOWN + 50])
  })

  it('marks what was found, and says a value it does not have as …', () => {
    expect(marked('My chat', 'CHA')).toEqual([{ text: 'My ', hit: false }, { text: 'cha', hit: true }, { text: 't', hit: false }])
    expect(marked('My chat', 'roads')).toEqual([{ text: 'My chat', hit: false }])
    expect([valueText(models, 'emb'), valueText(models, 'gone'), valueText(who, 'anna')]).toEqual(['embed', '…', 'anna'])
  })
})
