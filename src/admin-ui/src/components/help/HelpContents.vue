<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink } from 'vue-router'
import type { HandbookFile } from '@/api/types'
import UiCard from '@/components/ui/UiCard.vue'
import { helpContents, helpLocation } from '@/utils/help'
import { HELP } from '@/utils/labels'

const props = defineProps<{ files: readonly HandbookFile[]; narrow?: boolean }>()
/** A long list takes the whole width, in two columns. */
const groups = computed(() => helpContents(props.files).map((g) => ({ ...g, long: !props.narrow && g.files.length > 15 })))
</script>

<template>
  <div class="grid items-start gap-6" :class="{ 'lg:grid-cols-2': !narrow }" data-test="help-contents">
    <UiCard v-for="g in groups" :key="g.group" :title="HELP.groups[g.group]" :class="{ 'lg:col-span-2': g.long }">
      <ul :class="{ 'gap-6 lg:columns-2': g.long }">
        <li v-for="f in g.files" :key="f.path" class="break-inside-avoid pb-0.5">
          <RouterLink :to="helpLocation(f.path)" class="inline-flex min-h-6 items-center underline-offset-2 hover:underline max-md:min-h-11">{{ f.title }}</RouterLink>
        </li>
      </ul>
    </UiCard>
  </div>
</template>
