<script setup lang="ts">
/**
 * @component ProjectOverview
 * 專案明細上方區塊：標題列（專案代號、狀態、操作按鈕）與四張資訊卡（基本資料、時程、金額、狀態與提醒）。
 *
 * - tag 與提示詞依專案狀態組合（`shared/utils/project-overview.ts`）；資料來自專案詳情 API 的 `overview`，
 *   沒有對應讀取權限的區塊後端回傳 null，這裡就不顯示。
 * - 顏色沿用系統主題：狀態色用 `projectStatusColor`，圖示底色由主題主色混合容器底色推算。
 */
import { computed } from 'vue';
import { theme } from 'ant-design-vue';
import { CalendarOutlined, DollarOutlined, FileTextOutlined, FolderOutlined, InfoCircleOutlined, ScheduleOutlined } from '@ant-design/icons-vue';
import type { ProjectDetail } from '@/shared/services/business-service';
import { formatMoney, projectStatusColor, projectStatusLabel } from '@/shared/types/business';
import { useMe } from '@/app/composables/use-me';
import { durationDays, followUpTag, plannedEndTag, quoteProgressTag, warrantyTag } from '@/shared/utils/project-overview';

const props = defineProps<{ project: ProjectDetail }>();
const emit = defineEmits<{ status: [target: string]; edit: []; delete: [] }>();

const p = computed(() => props.project);
const o = computed(() => props.project.overview);
const duration = computed(() => durationDays(o.value.schedule.orderDate, o.value.schedule.plannedEndDate));
const endTag = computed(() => plannedEndTag(o.value.schedule, p.value.status));
const wTag = computed(() => warrantyTag(o.value.warranty, p.value.status));
const nextTag = computed(() => followUpTag(p.value.nextFollowUpOn, p.value.status));
const quote = computed(() => quoteProgressTag(o.value.quoteProgress));
// 待開發票只在成交之後的階段有意義；評估中、未成案不顯示。
const showBilling = computed(() => !!o.value.billing && !['evaluating', 'lost'].includes(p.value.status));
// 沒有 followups:read 時 pendingFollowUps 為 null，下次行程整塊不顯示。
const showNext = computed(() => p.value.pendingFollowUps !== null);
// quoteProgress 為 null 可能是沒有報價或沒有權限，以權限區分：有 quotes:read 時才顯示「尚未報價」。
const { can } = useMe();
const showQuote = computed(() => p.value.status === 'evaluating' && can('quotes', 'read'));

const { token } = theme.useToken();
const tint = (color: string) => `color-mix(in srgb, ${color} 12%, ${token.value.colorBgContainer})`;
const vars = computed(() => ({
  '--ov-primary': token.value.colorPrimary,
  '--ov-primary-bg': tint(token.value.colorPrimary),
  '--ov-warning': token.value.colorWarning,
  '--ov-warning-bg': tint(token.value.colorWarning),
  '--ov-info': token.value.colorInfo,
  '--ov-info-bg': tint(token.value.colorInfo),
  '--ov-border': token.value.colorBorderSecondary,
  '--ov-fill': token.value.colorFillQuaternary,
  '--ov-muted': token.value.colorTextSecondary,
  '--ov-highlight-bg': `color-mix(in srgb, ${token.value.colorPrimary} 6%, ${token.value.colorBgContainer})`,
  '--ov-radius': `${token.value.borderRadiusLG}px`,
}));
</script>

<template>
  <div class="overview" :style="vars">
    <div class="title-row">
      <div>
        <div class="code">
          專案代號：{{ p.projectNo }}
          <a-tag :color="projectStatusColor(p.status)" class="status-pill"><span class="dot" />{{ projectStatusLabel(p.status) }}</a-tag>
        </div>
        <h2>{{ p.name }}</h2>
      </div>
      <a-space wrap>
        <a-dropdown v-if="p.nextStatuses.length">
          <a-button type="primary">變更狀態</a-button>
          <template #overlay>
            <a-menu @click="({ key }: { key: string | number }) => emit('status', String(key))">
              <a-menu-item v-for="status in p.nextStatuses" :key="status">{{ projectStatusLabel(status) }}</a-menu-item>
            </a-menu>
          </template>
        </a-dropdown>
        <a-button v-if="p.canWrite && p.status !== 'closed'" @click="emit('edit')">編輯</a-button>
        <a-button v-if="p.canDelete" danger @click="emit('delete')">刪除</a-button>
      </a-space>
    </div>
    <a-alert v-if="!p.canWrite" type="info" show-icon message="您對此專案只有檢視權限。" class="readonly" />

    <div class="cards">
      <section class="card">
        <h3><span class="icon primary"><FolderOutlined /></span>專案基本資料</h3>
        <dl>
          <dt>客戶</dt>
          <dd class="strong">{{ p.client.name }}</dd>
          <dt>負責人</dt>
          <dd class="strong">{{ p.owner.displayName }}</dd>
          <dt>部門</dt>
          <dd class="strong">{{ p.departmentName ?? '—' }}</dd>
          <dt>專案說明</dt>
          <dd class="pre">{{ p.description || '—' }}</dd>
        </dl>
      </section>

      <section class="card">
        <h3><span class="icon primary"><CalendarOutlined /></span>時程資訊</h3>
        <dl>
          <dt>下單日期</dt>
          <dd class="num">{{ o.schedule.orderDate ?? '—' }}</dd>
          <dt>完工期限</dt>
          <dd class="strong">{{ duration === null ? '—' : `下單後 ${duration} 天` }}</dd>
          <dt>預計完成日</dt>
          <dd class="num">
            {{ o.schedule.plannedEndDate ?? '—' }}
            <a-tag v-if="endTag" :color="endTag.color" class="tag">{{ endTag.text }}</a-tag>
          </dd>
          <dt>實際完成日</dt>
          <dd class="num">{{ o.schedule.completedOn ?? '—' }}</dd>
          <template v-if="o.warranty">
            <dt>保固期間</dt>
            <dd class="num">
              <template v-if="o.warranty.startDate">
                <span class="nowrap">{{ o.warranty.startDate }}</span> ~ <span class="nowrap">{{ o.warranty.endDate }}</span>
              </template>
              <template v-else>—</template>
              <div v-if="o.warranty.count > 1" class="muted warranty-count">共 {{ o.warranty.count }} 張保固，期間可能重疊，見「保固書」頁籤</div>
              <div v-if="wTag"><a-tag :color="wTag.color" class="tag block">{{ wTag.text }}</a-tag></div>
            </dd>
          </template>
        </dl>
      </section>

      <section class="card">
        <h3><span class="icon warning"><DollarOutlined /></span>金額資訊</h3>
        <div class="money">
          <div class="money-row head"><span>類型</span><span>未稅</span><span>含稅</span></div>
          <div class="money-row"><span>預估金額</span><span>{{ formatMoney(p.expectedAmount) }}</span><span>{{ formatMoney(o.amounts.expectedTotal) }}</span></div>
          <div class="money-row"><span>成交金額</span><span>{{ formatMoney(p.contractAmount) }}</span><span>{{ formatMoney(p.contractTotal) }}</span></div>
          <div v-if="o.amounts.orderTotal !== null" class="money-row highlight">
            <span>訂單金額</span><span>{{ formatMoney(o.amounts.orderAmount) }}</span><span>{{ formatMoney(o.amounts.orderTotal) }}</span>
          </div>
        </div>
      </section>

      <section class="card">
        <h3><span class="icon info"><InfoCircleOutlined /></span>狀態與提醒</h3>
        <div class="boxes">
          <div v-if="showNext" class="box">
            <ScheduleOutlined class="box-icon" />
            <div class="box-main">
              <div class="muted">下次行程</div>
              <div class="strong num">
                {{ p.nextFollowUpOn ?? '—' }}<span v-if="(p.pendingFollowUps ?? 0) > 1" class="muted count">共 {{ p.pendingFollowUps }} 件</span>
              </div>
            </div>
            <a-tag :color="nextTag.color" class="tag">{{ nextTag.text }}</a-tag>
          </div>

          <div v-if="showQuote" class="box">
            <FileTextOutlined class="box-icon" />
            <div class="box-main">
              <div class="muted">報價進度</div>
              <div class="strong">{{ quote.title }}</div>
            </div>
            <a-tag :color="quote.tag.color" class="tag">{{ quote.tag.text }}</a-tag>
          </div>

          <div v-if="p.status === 'lost' && o.lostReason" class="box column">
            <div class="box-head">
              <span class="muted">未成案原因</span>
              <span class="muted num">{{ o.lostReason.changedAt.slice(0, 10) }}</span>
            </div>
            <div class="pre">{{ o.lostReason.reason || '—' }}</div>
          </div>

          <div v-if="showBilling && o.billing" class="box column">
            <div class="box-head">
              <span class="amount" :class="{ zero: o.billing.pending === 0 }"><FileTextOutlined /> {{ formatMoney(o.billing.pending) }}</span>
              <a-tag :color="o.billing.pending > 0 ? 'orange' : 'default'" class="tag">{{ o.billing.pending > 0 ? '待開發票' : '已全部開票' }}</a-tag>
            </div>
            <div class="box-head small">
              <span class="nowrap">已出貨 {{ formatMoney(o.billing.shipped) }}</span>
              <span class="nowrap">已開票 {{ formatMoney(o.billing.invoiced) }}</span>
            </div>
            <div v-if="o.billing.overInvoiced > 0" class="over">多開發票 {{ formatMoney(o.billing.overInvoiced) }}（開票超過出貨，請追蹤）</div>
          </div>
        </div>
      </section>
    </div>
  </div>
</template>

<style scoped>
/* 開票超過出貨：與待開發票是不同訂單各自的問題，可能同時出現，所以另起一行。 */
.over {
  font-size: 12px;
  font-weight: 500;
  color: #cf1322;
}
.title-row {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 16px;
  flex-wrap: wrap;
}
.code {
  color: var(--ov-muted);
  font-size: 13px;
  display: flex;
  align-items: center;
  gap: 8px;
}
.status-pill {
  margin: 0;
  border-radius: 999px;
}
.dot {
  display: inline-block;
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: currentColor;
  margin-right: 5px;
  vertical-align: 1px;
}
h2 {
  margin: 6px 0 0;
  font-size: 22px;
}
.readonly {
  margin-top: 12px;
}
.nowrap {
  white-space: nowrap;
}
.cards {
  display: grid;
  /* 金額卡有三欄數字，給稍寬的比例，避免千分位數字擠在一起。 */
  grid-template-columns: minmax(0, 0.95fr) minmax(0, 1fr) minmax(0, 1.2fr) minmax(0, 1.1fr);
  gap: 16px;
  margin-top: 16px;
}
/* 依內容區實際寬度切換欄數：左側選單展開時，視窗寬度不能代表卡片可用的寬度。 */
.overview {
  container-type: inline-size;
}
@container (max-width: 1080px) {
  .cards {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}
@container (max-width: 600px) {
  .cards {
    grid-template-columns: minmax(0, 1fr);
  }
}
.card {
  border: 1px solid var(--ov-border);
  border-radius: var(--ov-radius);
  padding: 16px;
  min-width: 0;
}
h3 {
  display: flex;
  align-items: center;
  gap: 10px;
  margin: 0 0 14px;
  font-size: 15px;
}
.icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 30px;
  height: 30px;
  border-radius: 8px;
}
.icon.primary {
  color: var(--ov-primary);
  background: var(--ov-primary-bg);
}
.icon.warning {
  color: var(--ov-warning);
  background: var(--ov-warning-bg);
}
.icon.info {
  color: var(--ov-info);
  background: var(--ov-info-bg);
}
dl {
  display: grid;
  grid-template-columns: max-content minmax(0, 1fr);
  gap: 10px 16px;
  margin: 0;
}
dt {
  color: var(--ov-muted);
}
dd {
  margin: 0;
  overflow-wrap: anywhere;
}
.strong {
  font-weight: 600;
}
.num {
  font-variant-numeric: tabular-nums;
}
.pre {
  white-space: pre-wrap;
}
.tag {
  margin: 0 0 0 6px;
}
.tag.block {
  margin: 6px 0 0;
}
.money {
  background: var(--ov-fill);
  border-radius: 8px;
  overflow: hidden;
}
.money-row {
  display: grid;
  grid-template-columns: max-content minmax(0, 1fr) minmax(0, 1fr);
  gap: 12px;
  padding: 10px 12px;
  font-size: 13px;
  border-top: 1px solid var(--ov-border);
  font-variant-numeric: tabular-nums;
}
.money-row span:not(:first-child) {
  text-align: right;
}
.money-row.head {
  border-top: none;
  color: var(--ov-muted);
}
.money-row.highlight {
  background: var(--ov-highlight-bg);
  color: var(--ov-primary);
  font-weight: 600;
}
.boxes {
  display: flex;
  flex-direction: column;
  gap: 10px;
}
.box {
  display: flex;
  align-items: center;
  gap: 10px;
  border: 1px solid var(--ov-border);
  border-radius: 8px;
  padding: 10px 12px;
}
.box.column {
  flex-direction: column;
  align-items: stretch;
  gap: 6px;
}
.box-icon {
  color: var(--ov-muted);
}
.box-main {
  flex: 1;
  min-width: 0;
}
.box-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
}
.count {
  margin-left: 8px;
  font-weight: 400;
  white-space: nowrap;
}
.box-head.small {
  flex-wrap: wrap;
  color: var(--ov-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
.muted {
  color: var(--ov-muted);
  font-size: 12px;
}
.amount {
  color: var(--ov-warning);
  font-size: 18px;
  font-weight: 700;
  font-variant-numeric: tabular-nums;
}
.amount.zero {
  color: var(--ov-muted);
}
</style>
