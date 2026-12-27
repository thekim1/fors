/**
 * The Settings page's sections, in the order of the section list, grouped by the question people come with (layout rule 4).
 * The id is in the address (`/settings/retention`). Built as Källa's Settings page, so the two look and behave alike.
 */
export const SETTINGS_GROUPS = [
  {
    id: 'network',
    label: 'Network',
    sections: [
      {
        id: 'trusted-proxies',
        label: 'Trusted proxies',
        description: 'The reverse proxies in front of the gateway whose forwarded client address is trusted.',
        keywords: ['client address', 'ip', 'forwarded'],
      },
    ],
  },
  {
    id: 'data',
    label: 'Data',
    sections: [
      {
        id: 'retention',
        label: 'Data retention',
        description: 'How long request data and the audit log are kept. Older data is removed every night.',
        keywords: ['delete', 'purge', 'gdpr', 'days'],
      },
      {
        id: 'personal-data',
        label: 'Personal data',
        description: 'Your own kinds of personal data to look for, and what not to flag.',
        keywords: ['pii', 'filter', 'personnummer', 'regex', 'pattern', 'redact', 'exception', 'false positive'],
      },
      {
        id: 'request-logging',
        label: 'Request logging',
        description: 'Whether the gateway log has a line for every request or only for those with a problem.',
        keywords: ['log', 'prompts'],
      },
    ],
  },
  {
    id: 'models',
    label: 'Models',
    sections: [
      {
        id: 'model-prices',
        label: 'Model prices',
        description: 'How models’ list prices are kept up to date.',
        keywords: ['models.dev', 'price list', 'cost'],
      },
      {
        id: 'missing-costs',
        label: 'Missing costs',
        description: 'Fill in the cost of requests made before their model had a price.',
        keywords: ['recalculate', 'price', 'cost', 'unpriced', 'zero'],
      },
      {
        id: 'model-availability',
        label: 'Model availability',
        description: 'The daily check for models a provider no longer offers.',
        keywords: ['removed', 'retired', 'deprecated', 'discover', 'unlisted'],
      },
    ],
  },
  {
    id: 'monitoring',
    label: 'Monitoring',
    sections: [
      {
        id: 'email',
        label: 'Email notifications',
        description: 'Who is emailed when something needs attention, and through which mail server.',
        keywords: ['notifications', 'mail', 'smtp', 'recipients', 'alerts', 'test'],
      },
      {
        id: 'alerts',
        label: 'Alerts',
        description: 'Messages to Teams, Slack or a service of your own about budgets and provider accounts.',
        keywords: ['notifications', 'webhook', 'teams', 'slack', 'test'],
      },
    ],
  },
  {
    id: 'console',
    label: 'This console',
    sections: [
      {
        id: 'branding',
        label: 'Branding',
        description: 'The logo and organisation name at the top of the menu and on the sign-in page. Others see a change when they next open or reload the console.',
        keywords: ['logo', 'organisation', 'name', 'municipality'],
      },
      {
        id: 'sign-in',
        label: 'Sign-in',
        description: 'The identity provider people sign in to this console with, and where each value is set.',
        keywords: ['oidc', 'identity provider', 'authority', 'client secret', 'setup'],
      },
      {
        id: 'version',
        label: 'Version',
        description: 'The version that is running and the newest release.',
        keywords: ['update', 'release', 'upgrade'],
      },
    ],
  },
] as const

export type SettingsSection = (typeof SETTINGS_GROUPS)[number]['sections'][number]

export const SETTINGS_SECTIONS: readonly SettingsSection[] = SETTINGS_GROUPS.flatMap((g): readonly SettingsSection[] => g.sections)

/** The section an address names; the first one without a section or with an unknown one. */
export function settingsSection(id: string | undefined): SettingsSection {
  return SETTINGS_SECTIONS.find((s) => s.id === id) ?? SETTINGS_SECTIONS[0]!
}
