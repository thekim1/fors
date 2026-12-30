import type { RouteLocationRaw } from 'vue-router'
import type { AttentionItem, AttentionKind, AttentionSeverity, EmailFailure } from '@/api/types'
import { alertSpentOf } from './budgets'
import { formatDate, formatDateTime, todayIso } from './format'
import { EMAIL_FAILURE_TEXT, SCOPE_LABEL, plural, type Tone } from './labels'

/** An item as the Overview shows it: what it is, what it means, and the page where it is fixed. */
export interface AttentionView {
  key: string
  label: string
  icon: string
  tone: Tone
  title: string
  body: string
  action: string
  to: RouteLocationRaw
}

const TONE: Record<AttentionSeverity, Tone> = { Critical: 'danger', Warning: 'warn', Notice: 'neutral' }

/** "a", "a and b", "a, b and 3 more". */
export function someOf(names: readonly string[], shown = 3): string {
  if (names.length <= 1) return names[0] ?? ''
  if (names.length <= shown) return `${names.slice(0, -1).join(', ')} and ${names.at(-1)}`
  return `${names.slice(0, shown - 1).join(', ')} and ${names.length - shown + 1} more`
}

const models = (query: Record<string, string>) => ({ name: 'providers', query: { tab: 'models', ...query } })
const rule = (item: AttentionItem) => ({ name: 'routing-rules', params: { rule: item.id } })

const VIEWS: Record<AttentionKind, (item: AttentionItem) => Omit<AttentionView, 'key' | 'tone' | 'title'>> = {
  CredentialRejected: (item) => ({
    label: 'Credential rejected', icon: 'key',
    body: 'The provider does not accept the stored credential. Requests use other providers where a route has one, and fail otherwise. Save a new credential.',
    action: 'Open provider', to: { name: 'providers', query: { q: item.name } },
  }),
  OutOfCredit: () => ({
    label: 'Out of credit', icon: 'money_off',
    body: 'The provider says the account has no credit left or has reached its spending limit. Requests use other providers where a route has one, and fail otherwise. Add credit, then close the circuit to use the provider at once.',
    action: 'Open Health & operations', to: { name: 'ops' },
  }),
  CircuitOpen: () => ({
    label: 'Circuit open', icon: 'bolt', body: 'Requests try this provider only after all others, until the circuit closes.', action: 'Open Health & operations', to: { name: 'ops' },
  }),
  ModelsUnlisted: (item) => {
    const names = item.models ?? []
    const failing = item.failing ?? []
    return {
      label: 'Model no longer offered', icon: 'block',
      body: `${names.length === 1 ? names[0] + ' is' : plural(names.length, 'model') + ' are'} no longer offered by the provider.` +
        (failing.length ? ` ${someOf(failing)} ${failing.length === 1 ? 'has' : 'have'} no working target left.` : ' Routes use their other targets.'),
      action: 'Review', to: { name: 'providers', query: { unlisted: item.id } },
    }
  },
  RouteFails: (item) => ({
    label: 'Route fails', icon: 'alt_route', body: 'None of its targets works, so every request to the route fails.', action: 'Open route',
    to: { name: 'routes', params: { route: item.name } },
  }),
  RuleFails: (item) => ({
    label: 'Routing rule fails', icon: 'rule', body: 'None of its targets and fallbacks works, so every request the rule matches fails.', action: 'Open rule', to: rule(item),
  }),
  BudgetAlert: ({ alert, severity }) => ({
    label: 'Budget alert', icon: 'payments',
    body: alert
      ? `${SCOPE_LABEL[alert.scope]} ${alert.spentTokens != null ? 'token quota' : 'budget'} passed ${alert.thresholdPercent}%: ${alertSpentOf(alert)}.` +
        (severity === 'Critical' ? ' Requests are refused until the period ends or the limit is raised.' : '')
      : '',
    action: 'Review', to: { name: 'budgets' },
  }),
  EmailFailing: (item) => ({
    label: 'Emails not delivered', icon: 'notifications', body: EMAIL_FAILURE_TEXT[item.message as EmailFailure] ?? 'The last email was not delivered.',
    // The empty id is the gateway's own mail server and lists; any other is a department's recipients.
    ...(/^[0-]*$/.test(item.id) ? { action: 'Open settings', to: { name: 'settings', params: { section: 'email' } } } : { action: 'Open department', to: { name: 'organisation', params: { department: item.id } } }),
  }),
  KeyExpiring: (item) => ({
    label: 'Key expires soon', icon: 'key',
    body: `The key of ${item.context} stops working ${formatDateTime(item.expiresAt)}. ` +
      (item.credentialKey ? 'It is an integration’s credential key: ask a gateway admin to rotate it or change its date.' : 'Rotate it or change its date.'),
    action: 'Open key',
    to: { name: 'keys', query: { key: item.id } },
  }),
  ModelRetiring: (item) => ({
    label: 'Model retires', icon: 'event_busy',
    body: `${item.context} ${(item.retiresOn ?? '') < todayIso() ? 'retired' : 'retires'} the model ${formatDate(item.retiresOn)}. Replace it with another one.`, action: 'Open model',
    to: models({ status: 'retiring', q: item.name }),
  }),
  RuleIgnored: (item) => ({
    label: 'Routing rule ignored', icon: 'rule', body: `The gateway does not use this rule. ${item.message ?? ''}`.trim(), action: 'Open rule', to: rule(item),
  }),
  RuleMissesModel: (item) => ({
    label: 'Routing rule', icon: 'rule', body: `The rule uses ${someOf(item.models ?? [])}, which ${item.models?.length === 1 ? 'does' : 'do'} not exist.`, action: 'Open rule', to: rule(item),
  }),
  RuleNeedsOwner: (item) => ({
    label: 'Routing rule needs an owner', icon: 'person_off', body: 'The key, team or department it was for no longer exists, so it never applies.', action: 'Open rule', to: rule(item),
  }),
  ModelsUnpriced: (item) => ({
    label: 'No price', icon: 'money_off',
    body: `The cost of ${someOf(item.models ?? [])} is not counted in usage and budgets. Set a price, 0 for a free model.`, action: 'Set price',
    to: models({ status: 'enabled', provider: item.id, price: 'unpriced' }),
  }),
}

export const attentionView = (item: AttentionItem): AttentionView => ({
  key: `${item.kind}-${item.id}`, tone: TONE[item.severity], title: item.name, ...VIEWS[item.kind](item),
})
