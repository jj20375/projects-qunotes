<script setup lang="ts">
/**
 * @component ProjectFollowUpsTab
 * 專案的跟進紀錄：上方列出這個專案全部的待處理事項（可一鍵標為完成），下方時間軸。
 * 時間軸每筆左側顯示約定日期與時間（不是記錄時間），右側只顯示對象，不顯示撰寫人。
 * 有約定日期的紀錄是待辦（待處理／已完成），沒有日期的只是單純記錄（日期欄顯示「-」）。
 * 時間軸由後端依約定日期由晚到早排序，日期越晚越上面，沒有日期的排最後。
 * 搜尋、類型與狀態篩選、分頁都由後端處理；「載入更多」向 API 取下一頁。
 * 寫入後以後端回傳的專案跟進狀態更新專案明細快取，頂部資訊與卡片一起更新。
 */
import { computed, reactive, ref, type Component } from 'vue';
import dayjs from 'dayjs';
import { message, Modal, theme } from 'ant-design-vue';
import { useInfiniteQuery, useQueryClient } from '@tanstack/vue-query';
import {
  CalendarOutlined,
  CarOutlined,
  CheckOutlined,
  DeleteOutlined,
  EditOutlined,
  FileTextOutlined,
  MailOutlined,
  MessageOutlined,
  PhoneOutlined,
  TeamOutlined,
  UndoOutlined,
  UserOutlined,
} from '@ant-design/icons-vue';
import type { ProjectDetail } from '@/shared/services/business-service';
import ReminderTag from '@/app/components/ReminderTag.vue';
import {
  completeFollowUpApi,
  deleteFollowUpApi,
  FOLLOW_UP_STATUSES,
  FOLLOW_UP_TYPES,
  followUpDue,
  followUpTypeLabel,
  followUpWhen,
  listProjectFollowUpsApi,
  reopenFollowUpApi,
  type FollowUp,
  type FollowUpProjectState,
  type FollowUpStatus,
} from '@/shared/services/followup-service';
import ProjectFollowUpFormModal from './ProjectFollowUpFormModal.vue';

const props = defineProps<{ project: ProjectDetail }>();
const queryClient = useQueryClient();
const filters = reactive({ keyword: '', type: undefined as string | undefined, status: undefined as FollowUpStatus | undefined });
const keywordInput = ref('');

const list = useInfiniteQuery({
  queryKey: ['followups', props.project.id, filters],
  queryFn: ({ pageParam }) =>
    listProjectFollowUpsApi(props.project.id, { keyword: filters.keyword || undefined, type: filters.type, status: filters.status, page: pageParam, pageSize: 20 }),
  initialPageParam: 1,
  getNextPageParam: (last) => (last.page * last.pageSize < last.total ? last.page + 1 : undefined),
});
const pages = computed(() => list.data.value?.pages ?? []);
const items = computed(() => pages.value.flatMap((page) => page.items));
const first = computed(() => pages.value[0]);
// 全部待處理由 API 一次給齊（不受篩選與分頁影響），通常只有幾筆。
const pending = computed(() => first.value?.pending ?? []);
const dueOf = (row: FollowUp) => followUpDue(row.nextFollowUpOn, props.project.status);
const summaryState = computed(() => {
  const states = pending.value.map((row) => dueOf(row).state);
  return states.includes('overdue') ? 'overdue' : states.includes('today') ? 'today' : 'normal';
});
const busyId = ref('');
const typeIcons: Record<string, Component> = {
  call: PhoneOutlined,
  visit: CarOutlined,
  meeting: TeamOutlined,
  email: MailOutlined,
  message: MessageOutlined,
  other: FileTextOutlined,
};

async function applyState(state: FollowUpProjectState) {
  // 後端的 pendingCount 在專案明細裡叫 pendingFollowUps，欄位名稱不同不能直接展開合併。
  queryClient.setQueryData<ProjectDetail>(['project', props.project.id], (old) =>
    old
      ? { ...old, lastFollowUpAt: state.lastFollowUpAt, nextFollowUpOn: state.nextFollowUpOn, nextAction: state.nextAction, pendingFollowUps: state.pendingCount }
      : old
  );
  await queryClient.invalidateQueries({ queryKey: ['followups', props.project.id] });
  // 待辦變了，頁首鈴鐺的通知與首頁的待辦也跟著變；不重新整理的話要等下一輪輪詢才會更新。
  await queryClient.invalidateQueries({ queryKey: ['notifications'] });
  await queryClient.invalidateQueries({ queryKey: ['followup-todo'] });
}

const formOpen = ref(false);
const editing = ref<FollowUp | null>(null);
function open(row: FollowUp | null) {
  editing.value = row;
  formOpen.value = true;
}

/** 標為完成或重新開啟；同一時間只處理一筆，避免連點。 */
async function toggleDone(row: FollowUp) {
  if (busyId.value) return;
  busyId.value = row.id;
  try {
    const reopening = row.status === 'done';
    await applyState((reopening ? await reopenFollowUpApi(row.id) : await completeFollowUpApi(row.id)).project);
    message.success(reopening ? '已重新開啟為待處理' : '已標為完成');
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    busyId.value = '';
  }
}

function remove(row: FollowUp) {
  Modal.confirm({
    title: `刪除「${row.summary}」？`,
    okType: 'danger',
    onOk: async () => {
      try {
        await applyState((await deleteFollowUpApi(row.id)).project);
        message.success('已刪除');
      } catch (error) {
        message.error((error as Error).message);
      }
    },
  });
}

// 一列的顏色由狀態決定：逾期紅、今天橘、待處理主色、已完成綠、沒有約定日期的單純記錄灰。
// 已停止的專案（未成案、已結案）的待辦不列入待跟進，所以不標逾期，維持一般的待處理顏色。
function stateOf(row: FollowUp): 'overdue' | 'today' | 'pending' | 'done' | 'log' {
  if (!row.nextFollowUpOn) return 'log';
  if (row.status === 'done') return 'done';
  const due = dueOf(row).state;
  return due === 'overdue' || due === 'today' ? due : 'pending';
}

function planText(row: FollowUp) {
  if (row.status === 'pending') {
    const due = dueOf(row);
    if (due.state === 'overdue') return `待處理，逾期 ${-due.days} 天`;
    return due.state === 'today' ? '待處理，今天' : '待處理';
  }
  // 舊資料被後來的紀錄取代而轉成已完成時沒有完成者與時間，只顯示「已完成」。
  const by = row.completedBy ? (row.completedBy.displayName ?? '—') : '';
  const at = row.completedAt ? dayjs(row.completedAt).format('YYYY-MM-DD HH:mm') : '';
  if (!by && !at) return '已完成';
  // 刻意不寫「於…完成」：狀態標籤跟在主旨後面，文字太長會被擠到下一行。
  return `已完成｜${[by, at].filter(Boolean).join(' ')}`;
}

// 配色取自 AdminShell 設定的主題 token，主色改了這裡會跟著變；底色用 color-mix 混容器底色，避免深色主色推算出灰灰的淺色。
const { token } = theme.useToken();
const feedVars = computed(() => ({
  '--f-bg': token.value.colorBgContainer,
  '--f-primary': token.value.colorPrimary,
  '--f-error': token.value.colorError,
  '--f-warning': token.value.colorWarning,
  '--f-success': token.value.colorSuccess,
  '--f-line': token.value.colorBorderSecondary,
  '--f-text': token.value.colorText,
  '--f-muted': token.value.colorTextSecondary,
  '--f-faint': token.value.colorTextTertiary,
}));

function search() {
  filters.keyword = keywordInput.value.trim();
}
</script>

<template>
  <a-space direction="vertical" :size="16" style="width: 100%">
    <a-card size="small" :class="['next', summaryState]">
      <template v-if="pending.length">
        <div class="next-title">
          <strong>待處理 {{ pending.length }} 件</strong>
          <a-tag class="app-display-tag" v-if="project.status === 'lost' || project.status === 'closed'">專案已停止，不列入待跟進</a-tag>
        </div>
        <ul class="pending">
          <li v-for="row in pending" :key="row.id">
            <span class="when">{{ followUpWhen(row.nextFollowUpOn, row.nextFollowUpTime) }}</span>
            <ReminderTag v-if="dueOf(row).state === 'overdue'" variant="overdue">逾期 {{ -dueOf(row).days }} 天</ReminderTag>
            <ReminderTag v-else-if="dueOf(row).state === 'today'" variant="today">今天</ReminderTag>
            <span class="what">{{ row.summary }}</span>
            <span v-if="row.contactName" class="muted">· {{ row.contactName }}</span>
            <a-button v-if="first?.canUpdate" size="small" type="primary" ghost class="push" :loading="busyId === row.id" @click="toggleDone(row)">完成</a-button>
          </li>
        </ul>
      </template>
      <span v-else class="muted">目前沒有待處理的事</span>
    </a-card>

    <div class="toolbar">
      <a-space wrap>
        <a-input-search v-model:value="keywordInput" placeholder="主旨、內容、對象" allow-clear style="width: 240px" @search="search" />
        <a-select v-model:value="filters.type" :options="FOLLOW_UP_TYPES" allow-clear placeholder="全部類型" style="width: 120px" />
        <a-select v-model:value="filters.status" :options="FOLLOW_UP_STATUSES" allow-clear placeholder="全部狀態" style="width: 120px" />
      </a-space>
      <a-button v-if="first?.canCreate" type="primary" @click="open(null)">新增紀錄</a-button>
    </div>

    <a-skeleton v-if="list.isLoading.value" active />
    <a-alert v-else-if="list.isError.value" type="error" show-icon :message="(list.error.value as Error | null)?.message || '跟進紀錄載入失敗'">
      <template #action>
        <a-button size="small" @click="list.refetch()">重新載入</a-button>
      </template>
    </a-alert>
    <a-empty v-else-if="items.length === 0" description="還沒有跟進紀錄" />
    <ol v-else class="feed" :style="feedVars">
      <li v-for="row in items" :key="row.id" :class="['entry', stateOf(row)]">
        <span class="rail"><span class="node"><component :is="typeIcons[row.type] ?? FileTextOutlined" /></span></span>
        <div class="when">
          <div v-if="row.nextFollowUpOn" class="time">{{ followUpWhen(row.nextFollowUpOn, row.nextFollowUpTime) }}</div>
          <div v-else class="time none">-</div>
          <span class="type-tag">{{ followUpTypeLabel(row.type) }}</span>
        </div>
        <div class="main">
          <div class="summary">
            <span class="summary-text">{{ row.summary }}</span>
            <span v-if="row.nextFollowUpOn" class="plan"><CalendarOutlined />{{ planText(row) }}</span>
          </div>
          <div v-if="row.content" class="content">{{ row.content }}</div>
          <div v-if="row.updatedBy" class="edited">由 {{ row.updatedBy.displayName ?? '—' }} 修改於 {{ dayjs(row.updatedAt).format('YYYY-MM-DD HH:mm') }}</div>
        </div>
        <div class="who">
          <template v-if="row.contactName">
            <span class="who-label">聯絡對象</span>
            <span class="who-name"><UserOutlined /><span>{{ row.contactName }}</span></span>
          </template>
        </div>
        <div class="ops">
          <a-button v-if="first?.canUpdate && row.nextFollowUpOn && row.status === 'pending'" type="link" size="small" class="done-btn" :loading="busyId === row.id" @click="toggleDone(row)">
            <template #icon><CheckOutlined /></template>完成
          </a-button>
          <a-button v-else-if="first?.canUpdate && row.nextFollowUpOn" type="link" size="small" :loading="busyId === row.id" @click="toggleDone(row)">
            <template #icon><UndoOutlined /></template>重新開啟
          </a-button>
          <a-button v-if="first?.canUpdate" type="link" size="small" @click="open(row)">
            <template #icon><EditOutlined /></template>編輯
          </a-button>
          <a-button v-if="first?.canDelete" type="link" size="small" danger @click="remove(row)">
            <template #icon><DeleteOutlined /></template>刪除
          </a-button>
        </div>
      </li>
    </ol>
    <div v-if="list.hasNextPage.value" class="more">
      <a-button :loading="list.isFetchingNextPage.value" @click="list.fetchNextPage()">載入更多（共 {{ first?.total }} 筆）</a-button>
    </div>
  </a-space>

  <ProjectFollowUpFormModal :open="formOpen" :project-id="project.id" :record="editing" :pending="pending" @close="formOpen = false" @saved="applyState" />
</template>

<style scoped>
.next.overdue {
  border-color: #ffa39e;
  background: #fff1f0;
}
.next.today {
  border-color: #ffd591;
  background: #fff7e6;
}
.next-title {
  display: flex;
  align-items: center;
  gap: 8px;
}
.pending {
  list-style: none;
  margin: 8px 0 0;
  padding: 0;
}
.pending li {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  padding: 6px 0;
  border-top: 1px dashed rgba(0, 0, 0, 0.1);
}
.pending li:first-child {
  border-top: 0;
}
.when {
  font-variant-numeric: tabular-nums;
  font-weight: 600;
}
.what {
  font-weight: 500;
}
.push {
  margin-left: auto;
}
.toolbar {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}
/* 時間軸：左側節點與連續的線，右邊分四欄（約定日期與類型、主旨與內容、對象、操作）。 */
.feed {
  list-style: none;
  margin: 0;
  padding: 0;
}
.entry {
  --accent: var(--f-primary);
  display: grid;
  /* 操作欄固定寬度：按鈕數量不同（完成／重新開啟）時，其他欄才不會跟著左右偏移。 */
  grid-template-columns: 40px 150px minmax(0, 1fr) 190px 236px;
  grid-template-areas: 'rail when main who ops';
  /* 各欄在列內垂直置中（items-center）：內容長短不同時，日期、對象與操作都對齊在列的中線上。 */
  align-items: center;
  column-gap: 16px;
  padding: 14px 12px;
  border-bottom: 1px solid var(--f-line);
}
.entry:last-child {
  border-bottom: 0;
}
.entry:hover {
  background: color-mix(in srgb, var(--f-primary) 4%, var(--f-bg));
}
.entry.overdue {
  --accent: var(--f-error);
}
.entry.today {
  --accent: var(--f-warning);
}
.entry.done {
  --accent: var(--f-success);
}
.entry.log {
  --accent: var(--f-faint);
}
.rail {
  grid-area: rail;
  /* 撐滿整列高度，節點在中間；線才能貫穿整列。 */
  align-self: stretch;
  position: relative;
  display: flex;
  align-items: center;
  justify-content: center;
}
/* 線畫在整列高度（含上下 padding），列與列之間才不會斷；第一列從節點中心開始，最後一列到節點中心為止。 */
.rail::before {
  content: '';
  position: absolute;
  left: calc(50% - 1px);
  width: 2px;
  top: -14px;
  bottom: -14px;
  background: var(--f-line);
}
.entry:first-child .rail::before {
  top: 50%;
}
.entry:last-child .rail::before {
  bottom: 50%;
}
.entry:first-child:last-child .rail::before {
  display: none;
}
.node {
  position: relative;
  z-index: 1;
  width: 32px;
  height: 32px;
  border-radius: 50%;
  display: flex;
  align-items: center;
  justify-content: center;
  color: var(--accent);
  background: color-mix(in srgb, var(--accent) 12%, var(--f-bg));
  border: 1px solid color-mix(in srgb, var(--accent) 30%, var(--f-bg));
  box-shadow: 0 0 0 4px var(--f-bg);
}
.when {
  grid-area: when;
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 6px;
}
.time {
  font-weight: 600;
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
  color: var(--f-text);
}
.time.none {
  font-weight: 400;
  color: var(--f-faint);
}
.type-tag {
  display: inline-block;
  padding: 1px 12px;
  border-radius: 999px;
  font-size: 12px;
  line-height: 22px;
  color: var(--f-primary);
  background: color-mix(in srgb, var(--f-primary) 10%, var(--f-bg));
}
.main {
  grid-area: main;
  min-width: 0;
}
/* 狀態標籤緊跟在主旨後面，只佔文字寬度；主旨太長時標籤換到下一行。 */
.summary {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 4px 8px;
  margin-bottom: 2px;
}
.summary-text {
  font-size: 15px;
  font-weight: 600;
  color: var(--f-text);
}
.content {
  white-space: pre-wrap;
  color: var(--f-muted);
}
.plan {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 0 8px;
  border-radius: 999px;
  font-size: 12px;
  line-height: 22px;
  font-weight: 500;
  white-space: nowrap;
  color: var(--accent);
  background: color-mix(in srgb, var(--accent) 10%, var(--f-bg));
}
.edited {
  margin-top: 6px;
  font-size: 12px;
  color: var(--f-faint);
}
.who {
  grid-area: who;
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 2px;
  min-width: 0;
  color: var(--f-muted);
}
.who-label {
  font-size: 12px;
  color: var(--f-faint);
}
.who-name {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}
.who :deep(.anticon) {
  color: var(--f-primary);
}
.ops {
  grid-area: ops;
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 4px;
  white-space: nowrap;
}
/* 「完成」用主題的成功色（綠），與已完成的列同色；Ant Design 的連結按鈕 hover 色權重較高，所以 hover 要帶 .ant-btn-link。 */
.ops .done-btn.ant-btn-link,
.ops .done-btn.ant-btn-link:hover {
  color: var(--f-success);
}
.ops .done-btn.ant-btn-link:hover {
  color: color-mix(in srgb, var(--f-success) 78%, #000);
}
@media (max-width: 960px) {
  .entry {
    grid-template-columns: 40px minmax(0, 1fr);
    grid-template-areas:
      'rail when'
      'rail main'
      'rail who'
      'rail ops';
    row-gap: 4px;
  }
  /* 窄版一筆紀錄是上下堆疊，節點與線改回靠上對齊第一行。 */
  .rail {
    align-items: flex-start;
  }
  .entry:first-child .rail::before {
    top: 16px;
  }
  .entry:last-child .rail::before {
    bottom: auto;
    top: -14px;
    height: 30px;
  }
  .ops {
    justify-content: flex-start;
    margin-left: -8px;
  }
  /* 窄版上下堆疊，標題與姓名排成同一行，不多佔一行高度。 */
  .who {
    flex-direction: row;
    align-items: center;
    gap: 8px;
  }
}
.muted {
  color: #888;
}
.more {
  text-align: center;
}
</style>
