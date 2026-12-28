<script setup lang="ts">
import { RouterLink } from 'vue-router'
import AppIcon from '@/components/ui/AppIcon.vue'
import UiButton from '@/components/ui/UiButton.vue'
import { useHelpStore } from '@/stores/help'
import { helpLocation, HELP_ROUTE } from '@/utils/help'
import { COMMON, HELP } from '@/utils/labels'
import HelpReader from './HelpReader.vue'

/** The Help panel: beside the page where there is room for both (AppShell), else in a drawer. */
defineProps<{ titleId: string }>()
defineEmits<{ (e: 'close'): void }>()
const help = useHelpStore()
</script>

<template>
  <div class="flex h-full min-h-0 flex-col" data-test="help-panel">
    <header class="flex h-topbar shrink-0 items-center gap-2 border-b border-border pl-6 pr-3">
      <h2 :id="titleId" class="text-heading">{{ HELP.title }}</h2>
      <UiButton v-if="help.trail.length" variant="quiet" size="sm" icon="chevron_left" @click="help.back">{{ HELP.back }}</UiButton>
      <RouterLink
        :to="help.place.path ? helpLocation(help.place.path, help.place.anchor) : { name: HELP_ROUTE }"
        class="ml-auto inline-flex min-h-6 items-center text-small underline underline-offset-2 max-md:min-h-11"
      >{{ HELP.openAsPage }}</RouterLink>
      <UiButton variant="quiet" icon-only :aria-label="COMMON.closeHelp" data-test="help-close" @click="$emit('close')"><AppIcon name="close" /></UiButton>
    </header>
    <div class="min-h-0 flex-1"><HelpReader :place="help.place" @move="help.show" /></div>
  </div>
</template>
