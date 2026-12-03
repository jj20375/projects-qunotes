<script setup lang="ts">
/** @component ReminderTag 無圓點提醒標籤；日期與門檻由呼叫端既有業務邏輯決定。 */
import AppTag from './AppTag.vue';
import { REMINDER_TAG_TONES, type ReminderTagVariant } from '@/shared/utils/app-tags';

withDefaults(defineProps<{
  /** 逾期、即將到期、尚未到期、保固剩餘、中性或今天。 */
  variant?: ReminderTagVariant;
}>(), { variant: 'neutral' });
</script>

<template>
  <AppTag :tone="REMINDER_TAG_TONES[variant]" :variant="variant === 'today' ? 'today' : 'pill'"><slot /></AppTag>
</template>
