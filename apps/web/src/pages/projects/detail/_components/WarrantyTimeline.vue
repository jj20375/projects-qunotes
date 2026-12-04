<script setup lang="ts">
/**
 * @component WarrantyTimeline
 * 專案多張保固書的時間軸：所有保固書放在同一條時間軸上，一張一列，依保固開始日由早到晚排序（先後順序），
 * 期間重疊的部分用底色標出來，並畫出「今天」的位置，一眼看出現在有哪幾張保固同時有效、哪一張先到期。
 *
 * 排序只為了排版：這裡拿到的是整個專案的保固書（一個專案通常不到十張），不是分頁列表的一頁。
 */
import { computed } from 'vue';
import dayjs from 'dayjs';
import type { Warranty, WarrantyState } from '@/shared/services/document-service';

const props = defineProps<{
  /** 這個專案全部的保固書 */
  items: Warranty[];
  /** 狀態代碼對應的［顯示文字, Ant Design 標籤色］ */
  stateLabels: Record<WarrantyState, [string, string]>;
}>();

const rows = computed(() =>
  [...props.items].sort((a, b) => a.startDate.localeCompare(b.startDate) || a.endDate.localeCompare(b.endDate) || a.warrantyNo.localeCompare(b.warrantyNo)),
);

const today = dayjs().startOf('day');

// 時間軸一律包含今天：保固都還沒開始或都已結束時，也看得出和今天的距離。
const axis = computed(() => {
  const starts = rows.value.map((row) => dayjs(row.startDate));
  const ends = rows.value.map((row) => dayjs(row.endDate));
  const start = starts.reduce((min, value) => (value.isBefore(min) ? value : min), today);
  const end = ends.reduce((max, value) => (value.isAfter(max) ? value : max), today);
  // 迄日含當天，所以總天數要加 1。
  const days = end.diff(start, 'day') + 1;
  return { start, end, days };
});

function offset(date: dayjs.Dayjs | string): number {
  return (dayjs(date).diff(axis.value.start, 'day') / axis.value.days) * 100;
}
function width(from: string, to: string): number {
  return ((dayjs(to).diff(dayjs(from), 'day') + 1) / axis.value.days) * 100;
}

const todayLeft = computed(() => offset(today));

// 刻度間隔隨總長度變化，避免標籤擠在一起。
const ticks = computed(() => {
  const months = Math.ceil(axis.value.days / 30);
  const step = months <= 14 ? 1 : months <= 30 ? 3 : months <= 60 ? 6 : 12;
  const result: { label: string; left: number }[] = [];
  let cursor = axis.value.start.startOf('month');
  if (cursor.isBefore(axis.value.start)) cursor = cursor.add(1, 'month');
  while (!cursor.isAfter(axis.value.end)) {
    result.push({ label: cursor.format('YYYY-MM'), left: offset(cursor) });
    cursor = cursor.add(step, 'month');
  }
  return result;
});

// 掃描線找出同時有兩張以上保固有效的區段（迄日含當天，所以事件點用迄日隔天）。
const overlaps = computed(() => {
  const events = new Map<string, number>();
  for (const row of rows.value) {
    events.set(row.startDate, (events.get(row.startDate) ?? 0) + 1);
    const after = dayjs(row.endDate).add(1, 'day').format('YYYY-MM-DD');
    events.set(after, (events.get(after) ?? 0) - 1);
  }
  const days = [...events.keys()].sort();
  const segments: { from: string; to: string; count: number }[] = [];
  let active = 0;
  days.forEach((day, index) => {
    active += events.get(day) ?? 0;
    const next = days[index + 1];
    if (active >= 2 && next) segments.push({ from: day, to: dayjs(next).subtract(1, 'day').format('YYYY-MM-DD'), count: active });
  });
  return segments.map((segment) => ({ ...segment, left: offset(segment.from), width: width(segment.from, segment.to) }));
});

function barTitle(row: Warranty): string {
  const left = row.remainingDays >= 0 ? `剩 ${row.remainingDays} 天` : `已過期 ${-row.remainingDays} 天`;
  return `${row.subject}\n${row.startDate} ~ ${row.endDate}（${left}）`;
}
</script>

<template>
  <section class="timeline">
    <header class="head">
      <h4>保固時間軸</h4>
      <span class="hint">依保固開始日由早到晚排列；<span class="swatch overlap" />底色是同時有 2 張以上保固有效的期間</span>
    </header>
    <div class="scroll">
      <div class="gantt">
        <div class="axis">
          <div class="label-col" />
          <div class="track">
            <span v-for="tick in ticks" :key="tick.label" class="tick-label" :style="{ left: `${tick.left}%` }">{{ tick.label }}</span>
            <span class="today-label" :style="{ left: `${todayLeft}%` }">今天</span>
          </div>
        </div>
        <div class="body">
          <div class="layer">
            <span v-for="tick in ticks" :key="tick.label" class="grid-line" :style="{ left: `${tick.left}%` }" />
            <span v-for="segment in overlaps" :key="segment.from" class="overlap-band" :style="{ left: `${segment.left}%`, width: `${segment.width}%` }" :title="`${segment.from} ~ ${segment.to}：${segment.count} 張保固同時有效`" />
            <span class="today-line" :style="{ left: `${todayLeft}%` }" />
          </div>
          <div v-for="(row, index) in rows" :key="row.id" class="row">
            <div class="label-col">
              <span class="order">{{ index + 1 }}</span>
              <div class="names">
                <div class="subject" :title="row.subject">{{ row.subject }}</div>
                <div class="meta">
                  {{ row.warrantyNo }}
                  <a-tag :color="stateLabels[row.state][1]" class="state app-display-tag">{{ stateLabels[row.state][0] }}</a-tag>
                </div>
              </div>
            </div>
            <div class="track">
              <div class="bar" :class="`s-${row.state}`" :style="{ left: `${offset(row.startDate)}%`, width: `${width(row.startDate, row.endDate)}%` }" :title="barTitle(row)">
                <span class="bar-text">{{ row.startDate }} ~ {{ row.endDate }}</span>
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>
  </section>
</template>

<style scoped>
.timeline {
  margin-bottom: 16px;
  padding: 12px 16px 14px;
  border: 1px solid #f0f0f0;
  border-radius: 8px;
  background: #fff;
}
.head {
  display: flex;
  align-items: baseline;
  gap: 12px;
  flex-wrap: wrap;
  margin-bottom: 8px;
}
.head h4 {
  margin: 0;
  font-size: 14px;
}
.hint {
  font-size: 12px;
  color: #8c8c8c;
}
.swatch {
  display: inline-block;
  width: 12px;
  height: 10px;
  margin: 0 4px 0 2px;
  border-radius: 2px;
  vertical-align: -1px;
}
.swatch.overlap {
  background: rgba(250, 173, 20, 0.28);
  border: 1px solid rgba(250, 173, 20, 0.6);
}
/* 窄螢幕不壓縮時間軸，改成左右捲動。 */
.scroll {
  overflow-x: auto;
}
.gantt {
  --label-w: 230px;
  min-width: 720px;
}
.axis,
.row {
  display: grid;
  grid-template-columns: var(--label-w) minmax(0, 1fr);
  align-items: center;
}
.axis {
  height: 28px;
}
.track {
  position: relative;
  height: 100%;
}
.tick-label {
  position: absolute;
  top: 4px;
  transform: translateX(-50%);
  font-size: 11px;
  color: #8c8c8c;
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
}
.today-label {
  position: absolute;
  top: 0;
  transform: translateX(-50%);
  padding: 0 6px;
  border-radius: 3px;
  background: #cf1322;
  color: #fff;
  font-size: 11px;
  line-height: 16px;
  z-index: 2;
}
.body {
  position: relative;
}
/* 格線、重疊底色與今天的線畫在同一層，蓋住所有列的右半（時間軸）區域。 */
.layer {
  position: absolute;
  top: 0;
  bottom: 0;
  left: var(--label-w);
  right: 0;
  pointer-events: none;
}
.grid-line {
  position: absolute;
  top: 0;
  bottom: 0;
  width: 1px;
  background: #f0f0f0;
}
.overlap-band {
  position: absolute;
  top: 0;
  bottom: 0;
  background: rgba(250, 173, 20, 0.2);
  border-left: 1px dashed rgba(250, 173, 20, 0.7);
  border-right: 1px dashed rgba(250, 173, 20, 0.7);
  pointer-events: auto;
}
.today-line {
  position: absolute;
  top: 0;
  bottom: 0;
  width: 0;
  border-left: 2px solid #cf1322;
  opacity: 0.8;
}
.row {
  position: relative;
  min-height: 52px;
  border-top: 1px solid #f5f5f5;
}
.label-col {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
  padding-right: 12px;
}
.order {
  flex: none;
  width: 20px;
  height: 20px;
  border-radius: 50%;
  background: #f0f0f0;
  color: #595959;
  font-size: 12px;
  line-height: 20px;
  text-align: center;
}
.names {
  min-width: 0;
}
.subject {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-weight: 500;
}
.meta {
  font-size: 12px;
  color: #8c8c8c;
}
.state {
  margin: 0 0 0 4px;
  font-size: 11px;
  line-height: 18px;
}
.bar {
  position: absolute;
  top: 50%;
  height: 26px;
  transform: translateY(-50%);
  border-radius: 6px;
  overflow: hidden;
  box-shadow: 0 1px 2px rgba(0, 0, 0, 0.12);
}
.bar-text {
  display: block;
  padding: 0 8px;
  font-size: 12px;
  line-height: 26px;
  color: #fff;
  white-space: nowrap;
  font-variant-numeric: tabular-nums;
}
.s-not_started {
  background: #8c8c8c;
}
.s-active {
  background: #389e0d;
}
.s-expiring {
  background: #d46b08;
}
.s-expired {
  background: #595959;
}
.s-note_outstanding {
  background: #cf1322;
}
.s-note_returned {
  background: #531dab;
}
</style>
