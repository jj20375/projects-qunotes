<script setup lang="ts">
/** @component ProjectTag 專案狀態與提醒膠囊；狀態顯示同色圓點，提醒僅顯示文字。 */
import { computed } from 'vue';
import { projectStatusLabel } from '@/shared/types/business';
import { PROJECT_STATUS_TONES, PROJECT_TAG_PALETTE, type ProjectTagTone } from '@/shared/utils/project-tags';

const props = withDefaults(defineProps<{
  status?: string;
  tone?: ProjectTagTone;
  /** 今天標籤尚待確認，保留原 Ant Design 外觀與顏色。 */
  preserveAppearance?: boolean;
}>(), { tone: 'default', preserveAppearance: false });
const palette = computed(() => PROJECT_TAG_PALETTE[props.status !== undefined ? PROJECT_STATUS_TONES[props.status] ?? 'default' : props.tone]);
</script>

<template>
  <a-tag
    :class="{ 'project-pill': !preserveAppearance }"
    :style="preserveAppearance ? undefined : palette"
    :color="preserveAppearance ? tone : undefined"
  ><span v-if="status !== undefined" class="project-pill-dot" aria-hidden="true" /><slot>{{ status !== undefined ? projectStatusLabel(status) : '' }}</slot></a-tag>
</template>

<style scoped>
.project-pill {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  margin: 0;
  padding: 0 9px;
  border-radius: 999px;
  white-space: nowrap;
}
.project-pill-dot {
  flex: 0 0 7px;
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: currentColor;
}
</style>
