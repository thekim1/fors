<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { RouterLink, useRouter } from 'vue-router'
import { useUnsavedGuard } from '@/composables/useUnsavedGuard'
import PageHeader from '@/components/ui/PageHeader.vue'
import SelectField from '@/components/ui/SelectField.vue'
import AlertsSection from '@/components/settings/AlertsSection.vue'
import BrandingSection from '@/components/settings/BrandingSection.vue'
import EmailSection from '@/components/settings/EmailSection.vue'
import MissingCostsSection from '@/components/settings/MissingCostsSection.vue'
import ModelAvailabilitySection from '@/components/settings/ModelAvailabilitySection.vue'
import ModelPricesSection from '@/components/settings/ModelPricesSection.vue'
import PersonalDataSection from '@/components/settings/PersonalDataSection.vue'
import RequestLogSection from '@/components/settings/RequestLogSection.vue'
import RetentionSection from '@/components/settings/RetentionSection.vue'
import SignInSection from '@/components/settings/SignInSection.vue'
import TrustedProxiesSection from '@/components/settings/TrustedProxiesSection.vue'
import VersionSection from '@/components/settings/VersionSection.vue'
import { SETTINGS_GROUPS, SETTINGS_SECTIONS, settingsSection } from '@/components/settings/settingsPage'

// The sections in a grouped list (a select on phones), the chosen one on the page. The address names it (`/settings/retention`).
const props = defineProps<{ section?: string }>()
const router = useRouter()
const current = computed(() => settingsSection(props.section))
const options = SETTINGS_SECTIONS.map((s) => ({ value: s.id, label: s.label }))

// Layout rule 7: another section is another address, so the route guard asks before unsaved changes are left.
const dirty = ref(false)
useUnsavedGuard(() => dirty.value)
watch(() => current.value.id, () => (dirty.value = false))

async function go(id: string): Promise<void> {
  const refused = await router.push({ name: 'settings', params: { section: id } })
  // The guard kept the page here, so the select shows the open section again.
  const select = document.getElementById('settings-section')
  if (refused && select instanceof HTMLSelectElement) select.value = current.value.id
}
</script>

<template>
  <PageHeader title="Settings" description="Gateway-wide settings. Only gateway admins can change them. Each section is saved on its own." />
  <div class="grid gap-8 md:grid-cols-[14rem_1fr]">
    <nav aria-label="Settings sections" class="max-md:hidden" data-test="settings-sections">
      <section v-for="g in SETTINGS_GROUPS" :key="g.id" class="mb-5" :aria-labelledby="`settings-group-${g.id}`">
        <h2 :id="`settings-group-${g.id}`" class="px-2 pb-1 text-caption font-medium uppercase tracking-wide text-fg-3">{{ g.label }}</h2>
        <ul class="grid gap-0.5">
          <li v-for="s in g.sections" :key="s.id">
            <RouterLink
              :to="{ name: 'settings', params: { section: s.id } }"
              :aria-current="s.id === current.id ? 'page' : undefined"
              class="flex h-ctl items-center rounded-control px-2.5 text-small text-fg-2 hover:bg-hover hover:text-fg aria-[current=page]:bg-surface aria-[current=page]:font-semibold aria-[current=page]:text-fg aria-[current=page]:shadow-1"
              :data-test="`settings-link-${s.id}`"
            >
              {{ s.label }}
            </RouterLink>
          </li>
        </ul>
      </section>
    </nav>
    <div class="md:hidden">
      <SelectField id="settings-section" :model-value="current.id" label="Section" :options="options" @update:model-value="go" />
    </div>
    <section class="min-w-0" aria-labelledby="settings-section-title" data-test="settings-section">
      <h2 id="settings-section-title" class="text-title-3 font-semibold">{{ current.label }}</h2>
      <p class="mb-6 mt-1 text-fg-2">{{ current.description }}</p>
      <!-- A page form is at most 680 px wide (layout rule 3). -->
      <div class="max-w-[680px]">
        <TrustedProxiesSection v-if="current.id === 'trusted-proxies'" @dirty="dirty = $event" />
        <RetentionSection v-else-if="current.id === 'retention'" @dirty="dirty = $event" />
        <PersonalDataSection v-else-if="current.id === 'personal-data'" @dirty="dirty = $event" />
        <RequestLogSection v-else-if="current.id === 'request-logging'" />
        <ModelPricesSection v-else-if="current.id === 'model-prices'" />
        <MissingCostsSection v-else-if="current.id === 'missing-costs'" />
        <ModelAvailabilitySection v-else-if="current.id === 'model-availability'" />
        <EmailSection v-else-if="current.id === 'email'" @dirty="dirty = $event" />
        <AlertsSection v-else-if="current.id === 'alerts'" />
        <BrandingSection v-else-if="current.id === 'branding'" @dirty="dirty = $event" />
        <SignInSection v-else-if="current.id === 'sign-in'" />
        <VersionSection v-else />
      </div>
    </section>
  </div>
</template>
