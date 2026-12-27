<script setup lang="ts">
import { computed } from 'vue'
import { RouterLink } from 'vue-router'
import type { HandbookFile } from '@/api/types'
import UiCard from '@/components/ui/UiCard.vue'
import { helpContents, helpLocation } from '@/utils/help'
import { HELP } from '@/utils/labels'

const props = defineProps<{ files: readonly HandbookFile[] }>()
const groups = computed(() => helpContents(props.files))
</script>

<template>
  <div class="grid items-start gap-6 lg:grid-cols-2" data-test="help-contents">
    <UiCard v-for="g in groups" :key="g.group" :title="HELP.groups[g.group]">
      <ul class="grid gap-0.5">
        <li v-for="f in g.files" :key="f.path">
          <RouterLink :to="helpLocation(f.path)" class="inline-flex min-h-6 items-center underline-offset-2 hover:underline max-md:min-h-11">{{ f.title }}</RouterLink>
        </li>
      </ul>
    </UiCard>
  </div>
</template>
