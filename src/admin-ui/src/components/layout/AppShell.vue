<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { RouterLink, useRoute } from 'vue-router'
import { useSearchLabel } from '@/composables/useItemSearch'
import { isNavItemActive, navGroups, mobileTabs, type NavItem } from '@/router/nav'
import { useAuthStore } from '@/stores/auth'
import { useBudgetsStore } from '@/stores/budgets'
import { useOpsStore } from '@/stores/ops'
import { useBrandingStore } from '@/stores/branding'
import { useHelpStore } from '@/stores/help'
import { useMedia } from '@/composables/useMedia'
import { HELP_ROUTE, helpPagePath } from '@/utils/help'
import { HELP } from '@/utils/labels'
import AppIcon from '@/components/ui/AppIcon.vue'
import HelpPanel from '@/components/help/HelpPanel.vue'
import ModalDialog from '@/components/ui/ModalDialog.vue'
import ToastRegion from '@/components/ui/ToastRegion.vue'
import CommandPalette from './CommandPalette.vue'
import BrandMark from './BrandMark.vue'
import MobileMenu from './MobileMenu.vue'
import SessionExpiryDialog from './SessionExpiryDialog.vue'
import UserMenu from './UserMenu.vue'

const auth = useAuthStore()
const budgets = useBudgetsStore()
const ops = useOpsStore()
const branding = useBrandingStore()
const route = useRoute()
const searchLabel = useSearchLabel()
const paletteOpen = ref(false)
const menuOpen = ref(false)

/**
 * The Help panel, about the page that is open. From 1 280 px it stands beside the page, and the side menu shows only its icons
 * until there is room for all three; below that it is a drawer over the page. On Help's own pages there is none.
 */
const help = useHelpStore()
const helpWide = useMedia('(min-width: 80rem)')
const helpOpen = computed(() => help.open && route.name !== HELP_ROUTE)
const helpDocked = computed(() => helpOpen.value && helpWide.value)
const helpPath = computed(() => helpPagePath(route) ?? '')
watch(helpPath, (path) => help.follow(path))
watch([() => route.fullPath, helpWide], () => {
  if (!helpWide.value || route.name === HELP_ROUTE) help.open = false
})
function closeHelp(): void {
  help.open = false
  if (helpWide.value) document.getElementById('help-button')?.focus()
}

const visible = (item: NavItem) => auth.canOpen(item)
const groups = computed(() =>
  navGroups.map((g) => ({ ...g, items: g.items.filter(visible) })).filter((g) => g.items.length > 0),
)
const tabs = computed(() => mobileTabs.filter(visible))

const openAlerts = computed(() => budgets.alerts.filter((a) => !a.acknowledged).length)
const badCircuits = computed(() => (ops.health?.providers ?? []).filter((p) => p.circuitState !== 'Closed').length)
function badgeCount(item: NavItem): number {
  if (item.badge === 'alerts') return openAlerts.value
  if (item.badge === 'circuits') return badCircuits.value
  return 0
}
const updateAvailable = computed(() => ops.version?.updateAvailable === true)

const now = ref(Date.now())
const clock = setInterval(() => (now.value = Date.now()), 30_000)
onBeforeUnmount(() => clearInterval(clock))
const sessionLeft = computed(() => {
  const at = auth.sessionExpiresAt?.getTime()
  if (!at) return null
  const mins = Math.max(0, Math.floor((at - now.value) / 60_000))
  return mins >= 60 ? `${Math.floor(mins / 60)} h ${mins % 60} min left` : `${mins} min left`
})

const isActive = (item: NavItem) => isNavItemActive(item, route.name)
/** On phones, Menu is highlighted when the open page is not one of the bottom tabs. */
const menuActive = computed(() => !tabs.value.some(isActive))
const menuBadge = computed(() => groups.value.some((g) => g.items.some((i) => !tabs.value.some((t) => t.name === i.name) && badgeCount(i) > 0)))

function onKey(event: KeyboardEvent): void {
  if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
    event.preventDefault()
    menuOpen.value = false
    paletteOpen.value = !paletteOpen.value
  }
}
onMounted(() => {
  window.addEventListener('keydown', onKey)
  if (auth.hasAnyRole(['department-admin'])) void budgets.loadAlerts()
  if (auth.isGatewayAdmin) {
    void ops.loadHealth()
    void ops.loadVersion()
  }
})
onBeforeUnmount(() => window.removeEventListener('keydown', onKey))

const signingOut = ref(false)
async function signOut(): Promise<void> {
  signingOut.value = true
  try {
    window.location.assign(await auth.logout())
  } finally {
    signingOut.value = false
  }
}
</script>

<template>
  <a
    href="#main"
    class="material-overlay fixed left-4 top-2 z-toast -translate-y-24 rounded-control px-4 py-2 text-small font-medium text-fg focus:translate-y-0"
  >Skip to main content</a>

  <div class="flex min-h-screen">
    <aside
      class="@container/side sticky top-0 hidden h-screen bg-sidebar [backdrop-filter:var(--blur)] shrink-0 flex-col gap-4 overflow-hidden border-r border-border p-4 md:flex md:w-[72px]"
      :class="helpDocked ? 'min-[102.5rem]:w-sidebar min-[102.5rem]:px-5' : 'lg:w-sidebar lg:px-5'"
    >
      <div class="flex items-center gap-3 px-1">
        <BrandMark />
        <span class="hidden min-w-0 @[160px]/side:block">
          <span class="block truncate text-body font-semibold text-fg">Fors</span>
          <span v-if="branding.organisationName" class="block truncate text-caption text-fg-3">{{ branding.organisationName }}</span>
        </span>
      </div>

      <nav aria-label="Main" class="-mx-1 flex min-h-0 flex-1 flex-col gap-4 overflow-y-auto px-1 @max-[160px]/side:gap-3">
        <section
          v-for="(g, gi) in groups"
          :key="g.id"
          :aria-labelledby="`nav-${g.id}`"
          class="flex flex-col gap-0.5"
          :class="{ '@max-[160px]/side:border-t @max-[160px]/side:border-border @max-[160px]/side:pt-3': gi > 0 }"
        >
          <h2 :id="`nav-${g.id}`" class="px-2 pb-1 text-caption font-medium uppercase tracking-wide text-fg-3 @max-[160px]/side:sr-only">{{ g.label }}</h2>
          <RouterLink
            v-for="item in g.items"
            :key="item.name"
            :to="{ name: item.name }"
            :aria-current="isActive(item) ? 'page' : undefined"
            :title="item.description ? `${item.label}: ${item.description}` : item.label"
            class="relative flex h-ctl items-center gap-3 rounded-control px-2.5 text-small text-fg-2 hover:bg-hover hover:text-fg aria-[current=page]:bg-surface aria-[current=page]:font-semibold aria-[current=page]:text-fg aria-[current=page]:shadow-1 @max-[160px]/side:justify-center"
          >
            <AppIcon :name="item.icon" :filled="isActive(item)" />
            <span class="hidden flex-1 truncate @[160px]/side:inline">{{ item.label }}</span>
            <span
              v-if="badgeCount(item) > 0"
              class="tabular hidden h-badge min-w-[22px] items-center justify-center rounded-chip bg-danger px-1.5 text-caption font-semibold text-danger-fg @[160px]/side:flex"
            >
              {{ badgeCount(item) }}<span class="sr-only"> need attention</span>
            </span>
            <template v-if="item.badge === 'update' && updateAvailable">
              <span class="-ml-2.5 hidden h-badge items-center rounded-chip bg-accent-soft px-1.5 text-caption font-semibold text-accent-ink @[160px]/side:flex">
                New<span class="sr-only"> version available</span>
              </span>
              <span class="absolute right-1.5 top-1.5 h-2 w-2 rounded-full bg-accent @[160px]/side:hidden" aria-hidden="true" />
            </template>
          </RouterLink>
        </section>
      </nav>

      <UserMenu :signing-out="signingOut" @sign-out="signOut" />
    </aside>

    <div class="flex min-w-0 flex-1 flex-col">
      <header class="bg-canvas-fixed sticky top-0 z-topbar flex h-topbar items-center gap-3 border-b border-border px-4 md:px-10">
        <div class="flex items-center gap-2 md:hidden">
          <BrandMark size="sm" />
          <span class="text-body font-semibold">Fors</span>
        </div>
        <button
          type="button"
          class="ml-auto flex h-ctl items-center gap-2 rounded-control bg-surface px-3 text-small text-fg-3 shadow-1 hover:text-fg max-md:w-ctl max-md:justify-center max-md:px-0 md:ml-0 md:w-80"
          @click="paletteOpen = true"
        >
          <AppIcon name="search" />
          <span class="hidden flex-1 text-left md:inline">{{ searchLabel }}</span>
          <kbd class="hidden rounded-chip px-1.5 text-caption md:inline" aria-hidden="true">Ctrl K</kbd>
          <span class="sr-only md:hidden">{{ searchLabel }}</span>
        </button>
        <button
          v-if="route.name !== HELP_ROUTE"
          id="help-button"
          type="button"
          :aria-expanded="helpOpen"
          :aria-controls="helpDocked ? 'help-panel' : undefined"
          class="flex h-ctl items-center gap-2 rounded-control px-3 text-small text-fg-2 hover:bg-hover hover:text-fg max-md:w-ctl max-md:justify-center max-md:px-0 md:order-last aria-expanded:bg-hover aria-expanded:text-fg"
          data-test="page-help"
          @click="helpOpen ? closeHelp() : help.openAt(helpPath)"
        >
          <AppIcon name="help" />
          <span class="max-md:sr-only">{{ HELP.title }}</span>
        </button>
        <div class="ml-auto hidden items-center gap-3 md:flex">
          <span
            class="inline-flex h-[26px] items-center gap-1.5 whitespace-nowrap rounded-[13px] px-2.5 text-caption font-medium"
            :class="auth.isDevelopment ? 'bg-warn-soft text-warn' : 'bg-ok-soft text-ok'"
          ><span class="size-1.5 rounded-full" :class="auth.isDevelopment ? 'bg-warn' : 'bg-ok'" aria-hidden="true"></span>{{ auth.isDevelopment ? 'Development' : 'Production' }}</span>
          <span v-if="sessionLeft" class="tabular whitespace-nowrap text-small text-fg-3">{{ sessionLeft }}</span>
        </div>
      </header>

      <main id="main" tabindex="-1" class="mx-auto w-full max-w-content px-4 pb-[calc(96px+env(safe-area-inset-bottom))] pt-6 outline-none md:px-10 md:pb-16 md:pt-9">
        <slot />
      </main>
    </div>

    <!-- eslint-disable-next-line vuejs-accessibility/no-static-element-interactions -->
    <aside v-if="helpDocked" id="help-panel" aria-labelledby="help-panel-title" class="sticky top-0 h-screen w-[400px] shrink-0 border-l border-border bg-surface" @keydown.esc="closeHelp">
      <HelpPanel title-id="help-panel-title" @close="closeHelp" />
    </aside>
  </div>

  <nav
    aria-label="Quick access"
    class="material fixed inset-x-0 bottom-0 z-topbar grid border-t border-border pb-[env(safe-area-inset-bottom)] md:hidden"
    :style="{ gridTemplateColumns: `repeat(${tabs.length + 1}, 1fr)` }"
  >
    <RouterLink
      v-for="item in tabs"
      :key="item.name"
      :to="{ name: item.name }"
      :aria-current="isActive(item) ? 'page' : undefined"
      class="relative flex h-16 flex-col items-center justify-center gap-0.5 text-caption text-fg-2 aria-[current=page]:font-semibold aria-[current=page]:text-fg"
    >
      <AppIcon :name="item.icon" :filled="isActive(item)" />
      {{ item.label }}
      <span v-if="badgeCount(item) > 0" class="absolute right-1/4 top-2 h-2 w-2 rounded-full bg-danger" aria-hidden="true" />
    </RouterLink>
    <button
      type="button"
      class="relative flex h-16 flex-col items-center justify-center gap-0.5 text-caption text-fg-2 aria-expanded:text-fg"
      :class="{ 'font-semibold text-fg': menuActive }"
      aria-haspopup="dialog"
      :aria-expanded="menuOpen"
      @click="menuOpen = true"
    >
      <AppIcon name="menu" :filled="menuActive" />
      Menu
      <span v-if="menuBadge || updateAvailable" class="absolute right-1/4 top-2 h-2 w-2 rounded-full" :class="menuBadge ? 'bg-danger' : 'bg-accent'" aria-hidden="true" />
    </button>
  </nav>

  <MobileMenu
    v-model:open="menuOpen"
    :groups="groups"
    :badge-count="badgeCount"
    :update-available="updateAvailable"
    :session-left="sessionLeft"
    :signing-out="signingOut"
    @search="paletteOpen = true"
    @sign-out="signOut"
  />
  <ModalDialog v-if="!helpWide" v-slot="{ titleId }" :open="helpOpen" class="material-overlay inset-y-0 right-0 h-dvh w-full max-w-drawer text-fg" @update:open="closeHelp">
    <HelpPanel :title-id="titleId" @close="closeHelp" />
  </ModalDialog>
  <CommandPalette v-model:open="paletteOpen" />
  <SessionExpiryDialog />
  <ToastRegion />
</template>
