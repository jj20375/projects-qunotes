<script setup lang="ts">
/** @component ProjectTag 專案狀態的薄包裝，保留歷史或未知狀態文字並以灰色呈現。 */
import StatusTag from './StatusTag.vue';
import { projectStatusLabel } from '@/shared/types/business';
import { PROJECT_STATUS_TONES } from '@/shared/utils/project-tags';

defineProps<{
  /** 專案狀態代碼。 */
  status: string;
}>();
</script>

<template>
  <StatusTag :tone="PROJECT_STATUS_TONES[status] ?? 'default'">{{ projectStatusLabel(status) }}</StatusTag>
</template>
