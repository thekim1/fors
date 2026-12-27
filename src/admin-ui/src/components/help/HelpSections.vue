<script setup lang="ts">
import { ref, useId, watch } from 'vue'
import { RouterLink } from 'vue-router'
import UiButton from '@/components/ui/UiButton.vue'
import { helpLocation } from '@/utils/help'
import { HELP } from '@/utils/labels'

/** The sections of a help page. Folded where it is above the text, so that a long list does not push the text off the screen. */
const props = defineProps<{ path: string; sections: { id: string; text: string }[]; narrow?: boolean }>()
const id = useId()
const open = ref(false)
watch(() => props.path, () => (open.value = false))
</script>

<template>
  <nav :aria-labelledby="id" class="rounded-card bg-sunken p-4" data-test="help-sections">
    <div class="flex items-center justify-between gap-2">
      <span :id="id" class="text-small font-semibold text-fg-2">{{ HELP.sections }}</span>
      <UiButton size="sm" :class="{ 'lg:hidden': !narrow }" :aria-expanded="open" :aria-controls="`${id}-list`" @click="open = !open">
        {{ open ? HELP.hideSections : HELP.showSections(sections.length) }}
      </UiButton>
    </div>
    <ul :id="`${id}-list`" class="mt-2 grid gap-0.5 text-small" :class="[{ 'max-lg:hidden': !open, '!hidden': narrow && !open }, narrow ? '' : 'lg:max-h-[70vh] lg:overflow-y-auto']">
      <li v-for="s in sections" :key="s.id">
        <RouterLink :to="helpLocation(path, s.id)" class="inline-flex min-h-6 items-center underline-offset-2 hover:underline max-md:min-h-11">{{ s.text }}</RouterLink>
      </li>
    </ul>
  </nav>
</template>
