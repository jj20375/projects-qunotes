<script setup lang="ts">
/**
 * @component SignaturePad
 * 輕量級 HTML5 Canvas 手寫簽名板（支援滑鼠、觸控筆與手機觸控，支援 HiDPI 清晰繪製）。
 * 簽名內容透過 update:modelValue 輸出 PNG Data URL；空白時輸出空字串。
 */
import { onMounted, ref } from 'vue';

const emit = defineEmits<{ 'update:modelValue': [value: string] }>();

const canvasRef = ref<HTMLCanvasElement | null>(null);
const drawing = ref(false);
const hasInk = ref(false);

const CSS_WIDTH = 520;
const CSS_HEIGHT = 170;

function getCtx(): CanvasRenderingContext2D | null {
  return canvasRef.value?.getContext('2d') ?? null;
}

function setupCanvas() {
  const canvas = canvasRef.value;
  if (!canvas) return;
  const dpr = Math.min(window.devicePixelRatio || 1, 2);
  canvas.width = CSS_WIDTH * dpr;
  canvas.height = CSS_HEIGHT * dpr;
  const ctx = canvas.getContext('2d');
  if (!ctx) return;
  ctx.scale(dpr, dpr);
  ctx.fillStyle = '#ffffff';
  ctx.fillRect(0, 0, CSS_WIDTH, CSS_HEIGHT);
  ctx.strokeStyle = '#111827';
  ctx.lineWidth = 2.4;
  ctx.lineCap = 'round';
  ctx.lineJoin = 'round';
}

onMounted(setupCanvas);

function pointOf(event: PointerEvent): { x: number; y: number } {
  const canvas = canvasRef.value!;
  const rect = canvas.getBoundingClientRect();
  return {
    x: ((event.clientX - rect.left) / rect.width) * CSS_WIDTH,
    y: ((event.clientY - rect.top) / rect.height) * CSS_HEIGHT,
  };
}

function onPointerDown(event: PointerEvent) {
  const canvas = canvasRef.value;
  const ctx = getCtx();
  if (!canvas || !ctx) return;
  canvas.setPointerCapture(event.pointerId);
  const { x, y } = pointOf(event);
  ctx.beginPath();
  ctx.moveTo(x, y);
  drawing.value = true;
}

function onPointerMove(event: PointerEvent) {
  if (!drawing.value) return;
  const ctx = getCtx();
  if (!ctx) return;
  const { x, y } = pointOf(event);
  ctx.lineTo(x, y);
  ctx.stroke();
  hasInk.value = true;
}

function onPointerUp(event: PointerEvent) {
  if (!drawing.value) return;
  drawing.value = false;
  const canvas = canvasRef.value;
  if (canvas?.hasPointerCapture(event.pointerId)) {
    canvas.releasePointerCapture(event.pointerId);
  }
  if (hasInk.value && canvas) {
    emit('update:modelValue', canvas.toDataURL('image/png'));
  }
}

function clear() {
  hasInk.value = false;
  setupCanvas();
  emit('update:modelValue', '');
}
</script>

<template>
  <div class="pad-wrap">
    <div class="pad-box">
      <canvas
        ref="canvasRef"
        class="pad-canvas"
        @pointerdown="onPointerDown"
        @pointermove="onPointerMove"
        @pointerup="onPointerUp"
        @pointercancel="onPointerUp"
      />
      <div v-if="!hasInk" class="pad-placeholder">請在此區域以滑鼠或手指手寫簽名（選填）</div>
    </div>
    <div class="pad-actions">
      <span class="pad-tip">{{ hasInk ? '已擷取手寫簽名' : '未簽名仍可憑姓名與 IP 時間戳記完成簽回' }}</span>
      <a-button size="small" :disabled="!hasInk" @click="clear">清除重簽</a-button>
    </div>
  </div>
</template>

<style scoped>
.pad-wrap {
  width: 100%;
}
.pad-box {
  position: relative;
  border: 1px dashed #bfbfbf;
  border-radius: 8px;
  background: #fff;
  overflow: hidden;
  touch-action: none;
}
.pad-canvas {
  display: block;
  width: 100%;
  max-width: 520px;
  height: 170px;
  cursor: crosshair;
  touch-action: none;
}
.pad-placeholder {
  position: absolute;
  inset: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  color: #bfbfbf;
  font-size: 13px;
  pointer-events: none;
  user-select: none;
}
.pad-actions {
  display: flex;
  justify-content: space-between;
  align-items: center;
  margin-top: 6px;
}
.pad-tip {
  font-size: 12px;
  color: #8c8c8c;
}
</style>
