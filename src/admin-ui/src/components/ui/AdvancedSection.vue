<script setup lang="ts">
/**
 * The settings of a form that most people leave alone, closed until someone opens them. `summary` says what they hold
 * now, so nothing that matters is hidden. The form opens the section when one of its fields has an error.
 */
withDefaults(defineProps<{ title?: string; summary: string }>(), { title: 'Advanced' })
const open = defineModel<boolean>('open', { default: false })
</script>

<template>
  <details :open="open" class="group rounded-input border border-border" @toggle="open = ($event.target as HTMLDetailsElement).open">
    <summary class="flex min-h-11 cursor-pointer flex-col gap-1 rounded-input px-4 py-3 hover:bg-hover">
      <span class="text-heading"><span aria-hidden="true" class="mr-2 inline-block transition-transform group-open:rotate-90 motion-reduce:transition-none">›</span>{{ title }}</span>
      <span class="text-small text-fg-2">{{ summary }}</span>
    </summary>
    <div class="flex flex-col gap-8 border-t border-border px-4 py-5"><slot /></div>
  </details>
</template>
