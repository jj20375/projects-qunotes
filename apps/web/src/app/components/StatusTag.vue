<script setup lang="ts">
/** @component StatusTag 顯示同色圓點的狀態膠囊。 */
import AppTag from './AppTag.vue';
import type { AppTagTone } from '@/shared/utils/app-tags';

withDefaults(defineProps<{
  /** 狀態配色，未指定時為灰色。 */
  tone?: AppTagTone;
}>(), { tone: 'default' });
</script>

<template>
  <AppTag :tone="tone" dot><slot /></AppTag>
</template>
