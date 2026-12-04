<script setup lang="ts">
/** @component AppTag 共用標籤外觀；今天保留 Ant Design 原生顏色，所有標籤皆為膠囊。 */
import { computed } from 'vue';
import { APP_TAG_PALETTE, type AppTagTone } from '@/shared/utils/app-tags';

const props = withDefaults(defineProps<{
  /** 膠囊色彩。 */
  tone?: AppTagTone;
  /** 今天保留既有 Ant Design 顏色，圓角不影響色彩來源。 */
  variant?: 'pill' | 'today';
  /** 狀態標籤顯示同色圓點。 */
  dot?: boolean;
}>(), { tone: 'default', variant: 'pill', dot: false });
const palette = computed(() => APP_TAG_PALETTE[props.tone]);
</script>

<template>
  <a-tag
    class="app-display-tag"
    :class="{ 'app-tag-pill': variant === 'pill' }"
    :style="variant === 'today' ? undefined : palette"
    :color="variant === 'today' ? 'orange' : undefined"
  ><span v-if="dot" class="app-tag-dot" aria-hidden="true" /><slot /></a-tag>
</template>

<style scoped>
.app-tag-pill {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  margin: 0;
  padding: 0 9px;
  border-radius: 999px;
  white-space: nowrap;
}
.app-tag-dot {
  flex: 0 0 7px;
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: currentColor;
}
</style>
