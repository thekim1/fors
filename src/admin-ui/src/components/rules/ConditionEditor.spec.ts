import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import type { ConditionCheck } from '@/api/types'
import { button } from '@/test/helpers'
import ConditionEditor from './ConditionEditor.vue'

const validate = vi.fn()
vi.mock('@/api', () => ({ api: { routingRules: { validate: (...a: unknown[]) => validate(...a) } } }))

const available = [
  { name: 'budget_used', type: 'Number' },
  { name: 'headers', type: 'TextMap' },
]
const valid = (variables: string[] = []): ConditionCheck => ({ valid: true, errors: [], variables, available })

function deferred<T>() {
  let resolve!: (value: T) => void
  const promise = new Promise<T>((r) => (resolve = r))
  return { promise, resolve }
}

/** The code view, for text the rows could show too. */
async function mountCode(modelValue: string) {
  const wrapper = mount(ConditionEditor, { props: { modelValue } })
  await flushPromises()
  await button(wrapper, 'Write as code').trigger('click')
  return wrapper
}

beforeEach(() => {
  validate.mockReset()
  vi.useFakeTimers()
})
afterEach(() => vi.useRealTimers())

describe('ConditionEditor', () => {
  it('checks the condition once on open, which also teaches it the variable names', async () => {
    validate.mockResolvedValue(valid())
    const wrapper = await mountCode('')
    expect(validate).toHaveBeenCalledTimes(1)
    expect(validate).toHaveBeenCalledWith('')
    expect(wrapper.findAll('button[aria-label^="Insert "]').map((b) => b.text())).toEqual(['budget_used', 'headers'])
    expect(wrapper.text()).toContain('No condition: the rule matches every request in its scope.')
  })

  it('waits until typing pauses before asking the server', async () => {
    validate.mockResolvedValue(valid(['budget_used']))
    const wrapper = mount(ConditionEditor, { props: { modelValue: '' } })
    await flushPromises()
    validate.mockClear()

    await wrapper.setProps({ modelValue: 'budget' })
    await vi.advanceTimersByTimeAsync(300)
    await wrapper.setProps({ modelValue: 'budget_used > 9' })
    await vi.advanceTimersByTimeAsync(399)
    expect(validate).not.toHaveBeenCalled()
    await vi.advanceTimersByTimeAsync(1)
    expect(validate).toHaveBeenCalledTimes(1)
    expect(validate).toHaveBeenCalledWith('budget_used > 9')
    await flushPromises()
    expect(wrapper.text()).toContain('Valid')
    expect(wrapper.text()).toContain('uses budget_used')
  })

  it('explains an invalid condition with the position and the offending text', async () => {
    const source = 'budget_used > 5 && budget_usd > 1'
    validate.mockResolvedValue({ valid: false, errors: [{ position: 19, length: 10, message: "Unknown variable 'budget_usd'." }], variables: [], available })
    const wrapper = mount(ConditionEditor, { props: { modelValue: source } })
    await flushPromises()
    expect(wrapper.text()).toContain("Unknown variable 'budget_usd'. (character 20)")
    expect(wrapper.find('mark').text()).toBe('budget_usd')
    expect(wrapper.find('textarea').attributes('aria-invalid')).toBe('true')
    expect(wrapper.find('[role="status"]').exists()).toBe(true)
    expect(wrapper.emitted('status')?.at(-1)).toEqual(['invalid'])
  })

  it('reports valid, so the form can be saved', async () => {
    validate.mockResolvedValue(valid(['headers']))
    const wrapper = await mountCode('headers["x"] == "y"')
    expect(wrapper.emitted('status')?.at(-1)).toEqual(['valid'])
    expect(wrapper.find('textarea').attributes('aria-invalid')).toBeUndefined()
  })

  it('never lets a slow answer for old text overwrite the answer for the current text', async () => {
    validate.mockResolvedValue(valid())
    const wrapper = mount(ConditionEditor, { props: { modelValue: '' } })
    await flushPromises()
    const slow = deferred<ConditionCheck>()
    const fast = deferred<ConditionCheck>()
    validate.mockReset().mockReturnValueOnce(slow.promise).mockReturnValueOnce(fast.promise)

    await wrapper.setProps({ modelValue: 'old' })
    await vi.advanceTimersByTimeAsync(400) // asks about "old" (slow)
    await wrapper.setProps({ modelValue: 'new' })
    await vi.advanceTimersByTimeAsync(400) // asks about "new" (fast)
    fast.resolve({ valid: true, errors: [], variables: ['headers'], available })
    await flushPromises()
    slow.resolve({ valid: false, errors: [{ position: 0, length: 3, message: 'stale problem' }], variables: [], available })
    await flushPromises()
    expect(wrapper.text()).toContain('Valid')
    expect(wrapper.text()).not.toContain('stale problem')
  })

  it('says so calmly when the server cannot be reached, without blocking the form', async () => {
    validate.mockRejectedValue(new Error('offline'))
    const wrapper = mount(ConditionEditor, { props: { modelValue: 'budget_used > 1' } })
    await flushPromises()
    expect(wrapper.text()).toContain('Couldn’t check the condition right now')
    expect(wrapper.emitted('status')?.at(-1)).toEqual(['unavailable'])
  })

  it('inserts a variable at the cursor and replaces the text with an example', async () => {
    validate.mockResolvedValue(valid())
    const wrapper = mount(ConditionEditor, { props: { modelValue: 'a  b' }, attachTo: document.body })
    await flushPromises()
    const element = wrapper.find('textarea').element as HTMLTextAreaElement
    element.setSelectionRange(2, 2)
    await wrapper.find('button[aria-label^="Insert budget_used"]').trigger('click')
    expect(wrapper.emitted('update:modelValue')?.at(-1)).toEqual(['a budget_used b'])

    const example = wrapper.findAll('button').find((b) => b.text() === 'Budget nearly used')!
    await example.trigger('click')
    expect(wrapper.emitted('update:modelValue')?.at(-1)).toEqual(['budget_used > 90'])
    wrapper.unmount()
  })

  it('shows a server field error under the field', async () => {
    validate.mockResolvedValue(valid())
    const wrapper = mount(ConditionEditor, { props: { modelValue: 'x', error: 'Fix the condition first.' } })
    await flushPromises()
    expect(wrapper.text()).toContain('Fix the condition first.')
  })
})

describe('ConditionEditor rows', () => {
  const field = (wrapper: ReturnType<typeof mount>, part: string) => wrapper.get(`#rule-condition-${part}-0`)

  it('builds a condition without code, and writes nothing until something is changed', async () => {
    validate.mockResolvedValue(valid())
    const wrapper = mount(ConditionEditor, { props: { modelValue: '', 'onUpdate:modelValue': (v: string) => void wrapper.setProps({ modelValue: v }) } })
    await flushPromises()
    expect(wrapper.find('textarea').exists()).toBe(false)
    expect(wrapper.emitted('update:modelValue')).toBeUndefined()

    await button(wrapper, 'Add condition').trigger('click')
    await field(wrapper, 'field').setValue('prompt_tokens')
    // Unfinished: not a valid condition, so the rule cannot be saved as one that matches everything.
    expect(wrapper.props('modelValue')).toBe('prompt_tokens >')
    expect(wrapper.text()).toContain('Not finished')
    await field(wrapper, 'value').setValue('20000')
    expect(wrapper.props('modelValue')).toBe('prompt_tokens > 20000')
    expect(wrapper.text()).toContain('As code: prompt_tokens > 20000')

    await button(wrapper, 'Add condition').trigger('click')
    await wrapper.get('#rule-condition-value-1').setValue('fors/chat')
    expect(wrapper.props('modelValue')).toBe('prompt_tokens > 20000 && model == "fors/chat"')
    await wrapper.get('button[aria-label="Remove condition 1"]').trigger('click')
    expect(wrapper.props('modelValue')).toBe('model == "fors/chat"')
  })

  it('opens text the rows cannot show as code, unchanged, and offers rows again when they can', async () => {
    validate.mockResolvedValue(valid())
    const wrapper = mount(ConditionEditor, { props: { modelValue: "model in ['a', 'b']" } })
    await flushPromises()
    expect((wrapper.get('textarea').element as HTMLTextAreaElement).value).toBe("model in ['a', 'b']")
    expect(wrapper.text()).toContain('can only be shown as code')
    expect(button(wrapper, 'Build').attributes('aria-disabled')).toBe('true')
    await button(wrapper, 'Build').trigger('click')
    expect(wrapper.find('textarea').exists()).toBe(true)

    await wrapper.setProps({ modelValue: 'budget_used > 90' })
    await button(wrapper, 'Build').trigger('click')
    expect((field(wrapper, 'value').element as HTMLInputElement).value).toBe('90')
    expect(wrapper.emitted('update:modelValue')).toBeUndefined()
  })

  it('blocks saving at once while a row is unfinished, and keeps the row when looking at the code', async () => {
    validate.mockResolvedValue(valid())
    const wrapper = mount(ConditionEditor, { props: { modelValue: 'pii_detected', 'onUpdate:modelValue': (v: string) => void wrapper.setProps({ modelValue: v }) } })
    await flushPromises()
    await button(wrapper, 'Add condition').trigger('click')
    expect(wrapper.emitted('status')?.at(-1)).toEqual(['invalid'])
    await wrapper.setProps({ error: 'Fix it.' })
    expect(wrapper.text()).toContain('Fill in every condition, or remove it.')
    expect(wrapper.text()).not.toContain('Not finished')
    expect(wrapper.text()).toContain('Enter what to compare with.')

    await button(wrapper, 'Write as code').trigger('click')
    expect((wrapper.get('textarea').element as HTMLTextAreaElement).value).toBe('pii_detected && model ==')
    await button(wrapper, 'Build').trigger('click')
    expect(wrapper.findAll('li')).toHaveLength(2)
    await wrapper.get('button[aria-label="Remove condition 2"]').trigger('click')
    expect(wrapper.props('modelValue')).toBe('pii_detected')
    expect(wrapper.emitted('status')?.at(-1)).toEqual(['checking'])
  })

  it('follows a condition set from outside, such as a template', async () => {
    validate.mockResolvedValue(valid())
    const wrapper = mount(ConditionEditor, { props: { modelValue: '' } })
    await wrapper.setProps({ modelValue: '!pii_detected' })
    expect((field(wrapper, 'op').element as HTMLSelectElement).value).toBe('no')
    await wrapper.setProps({ modelValue: 'pii_detected || budget_used > 90' })
    expect((wrapper.get('textarea').element as HTMLTextAreaElement).value).toBe('pii_detected || budget_used > 90')
    expect(wrapper.emitted('update:modelValue')).toBeUndefined()
  })
})
