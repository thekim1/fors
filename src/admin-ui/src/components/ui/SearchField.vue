<script setup lang="ts">
import { computed, useAttrs } from 'vue'
import AppIcon from './AppIcon.vue'

/** The search box of a list or a filter bar: its name (`label`) is for screen readers, the placeholder says what is searched. */
defineOptions({ inheritAttrs: false })
defineProps<{ id: string; label: string; modelValue: string; placeholder?: string }>()
defineEmits<{ (e: 'update:modelValue', value: string): void }>()
const attrs = useAttrs()
/** A class places the box; everything else (a key handler, say) is the input's. */
const own = computed(() => ({ ...attrs, class: undefined }))
</script>

<template>
  <div class="relative" :class="attrs.class">
    <label :for="id" class="sr-only">{{ label }}</label>
    <AppIcon name="search" class="pointer-events-none absolute left-3 top-1/2 -translate-y-1/2 text-fg-3" />
    <input
      :id="id" :value="modelValue" type="search" autocomplete="off" :placeholder="placeholder" class="field-input !pl-10" v-bind="own"
      @input="$emit('update:modelValue', ($event.target as HTMLInputElement).value)"
    />
  </div>
</template>
