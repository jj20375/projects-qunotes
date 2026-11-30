<script setup lang="ts">
/**
 * @component ProjectDetailView
 * 專案明細：基本資料、狀態流程、成員與狀態紀錄，以及跟進紀錄、報價單、訂單、出貨單、發票、保固書分頁（層級：定案報價 → 訂單 → 出貨／發票；保固書直接掛在專案下）。
 * 看不到的專案後端回 404，這裡顯示「找不到專案」，不區分是否存在。
 */
import { computed, ref } from 'vue';
import dayjs from 'dayjs';
import { message, Modal, theme } from 'ant-design-vue';
import { useQuery } from '@tanstack/vue-query';
import { ApiError } from '@/shared/api/http-client';
import { changeProjectStatusApi, deleteProjectApi, getProjectApi } from '@/shared/services/business-service';
import { formatDateTime, formatMoney, PROJECT_ROLES, projectStatusColor, projectStatusLabel } from '@/shared/types/business';
import ProjectFormModal from '../../_components/ProjectFormModal.vue';
import ProjectMembersModal from './ProjectMembersModal.vue';
import ProjectQuotesTab from './ProjectQuotesTab.vue';
import ProjectOrdersTab from './ProjectOrdersTab.vue';
import ProjectShipmentsTab from './ProjectShipmentsTab.vue';
import ProjectWarrantiesTab from './ProjectWarrantiesTab.vue';
import ProjectInvoicesTab from './ProjectInvoicesTab.vue';
import ProjectFollowUpsTab from './ProjectFollowUpsTab.vue';
import ProjectProfitTab from './ProjectProfitTab.vue';
import { followUpDue } from '@/shared/services/followup-service';
import AttachmentList from '@/app/components/AttachmentList.vue';
import { useMe } from '@/app/composables/use-me';
import { DATA_SCOPE_LABELS } from '@/shared/types/permissions';
import { withBasePath } from '@/shared/utils/base-path';

const projectId = new URLSearchParams(window.location.search).get('id') ?? '';
// 總表的連結會帶 tab=followups，直接開到跟進紀錄頁籤。
const requestedTab = ref(new URLSearchParams(window.location.search).get('tab') ?? 'members');
const { can, canOption, me } = useMe();
// 網址的 tab 可能指向沒權限或不存在的頁籤；權限資料載入後會重新計算，所以用 computed 而不是在初始化時判斷一次。
const tabVisible: Record<string, () => boolean> = {
  members: () => true,
  history: () => true,
  followups: () => can('followups', 'read'),
  quotes: () => can('quotes', 'read'),
  orders: () => can('orders', 'read'),
  shipments: () => can('orders', 'read'),
  invoices: () => can('invoices', 'read'),
  profit: () => can('projects', 'read') && canOption('quotes', 'view_cost'),
  warranties: () => can('warranties', 'read'),
  attachments: () => true,
};
const activeTab = computed({
  get: () => (tabVisible[requestedTab.value]?.() ? requestedTab.value : 'members'),
  set: (value: string) => { requestedTab.value = value; },
});
const project = useQuery({ queryKey: ['project', projectId], queryFn: () => getProjectApi(projectId), enabled: !!projectId, retry: false });
const notFound = computed(() => !projectId || (project.error.value instanceof ApiError && project.error.value.status === 404));
const p = computed(() => project.data.value);
const due = computed(() => followUpDue(p.value?.nextFollowUpOn, p.value?.status));

const editOpen = ref(false);
const membersOpen = ref(false);
const statusTarget = ref<string | null>(null);
const statusReason = ref('');
const statusSaving = ref(false);
const reasonRequired = computed(() => statusTarget.value === 'lost');
// 這些狀態屬於保固階段的自動管理範圍：有保固書時，系統會依保固日期與本票再調整，先提醒使用者。
const autoManaged = computed(() => ['in_progress', 'completed', 'under_warranty', 'warranty_expired'].includes(statusTarget.value ?? ''));

function openStatus(target: string) {
  statusTarget.value = target;
  statusReason.value = '';
}

async function submitStatus() {
  if (reasonRequired.value && !statusReason.value.trim()) {
    message.warning('請填寫原因');
    return;
  }
  statusSaving.value = true;
  try {
    await changeProjectStatusApi(projectId, statusTarget.value!, statusReason.value || undefined);
    message.success(`已變更為「${projectStatusLabel(statusTarget.value!)}」`);
    statusTarget.value = null;
    await project.refetch();
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    statusSaving.value = false;
  }
}

function confirmDelete() {
  Modal.confirm({
    title: `刪除專案「${p.value?.name}」？`,
    okType: 'danger',
    onOk: async () => {
      try {
        await deleteProjectApi(projectId);
        window.location.assign(withBasePath('/projects'));
      } catch (error) {
        message.error((error as Error).message);
      }
    },
  });
}

// 不是負責人或成員時，是因為資料範圍才看得到；顯示實際的範圍，而不是一律寫部門範圍。
const roleLabel = computed(() => {
  if (p.value?.myRole) return PROJECT_ROLES[p.value.myRole];
  if (!p.value?.canWrite) return '檢視';
  return `${DATA_SCOPE_LABELS[me.value?.scope.dataScope ?? 'department']}範圍`;
});

// 狀態紀錄的配色取自 AdminShell 設定的主題 token，主色改了這裡會跟著變。
// 主色 #1f4e79 偏深，Ant Design 推算出的 colorPrimaryBg 會變成灰藍，所以底色與框線改用主色混容器底色。
const { token } = theme.useToken();
const historyVars = computed(() => ({
  '--h-primary': token.value.colorPrimary,
  '--h-primary-bg': `color-mix(in srgb, ${token.value.colorPrimary} 6%, ${token.value.colorBgContainer})`,
  '--h-primary-border': `color-mix(in srgb, ${token.value.colorPrimary} 22%, ${token.value.colorBgContainer})`,
  '--h-line': token.value.colorBorderSecondary,
  '--h-dot': token.value.colorTextQuaternary,
  '--h-pill-bg': token.value.colorFillTertiary,
  '--h-pill-border': token.value.colorBorder,
  '--h-text': token.value.colorText,
  '--h-muted': token.value.colorTextSecondary,
  '--h-radius': `${token.value.borderRadiusLG}px`,
}));
</script>

<template>
  <a-result v-if="notFound" status="404" title="找不到專案" sub-title="專案不存在，或不在您的資料範圍內。">
    <template #extra><a-button type="primary" :href="withBasePath('/projects')">回專案列表</a-button></template>
  </a-result>
  <a-skeleton v-else-if="!p" active />
  <a-space v-else direction="vertical" :size="16" style="width: 100%">
    <a-card :bordered="false">
      <div class="header">
        <div>
          <div class="no">{{ p.projectNo }}</div>
          <h2>
            {{ p.name }}
            <a-tag :color="projectStatusColor(p.status)">{{ projectStatusLabel(p.status) }}</a-tag>
          </h2>
          <div class="sub">
            客戶：{{ p.client.name }} · 負責人：{{ p.owner.displayName }} · 我的身分：{{ roleLabel }}
          </div>
        </div>
        <a-space wrap>
          <a-dropdown v-if="p.nextStatuses.length">
            <a-button type="primary">變更狀態</a-button>
            <template #overlay>
              <a-menu @click="({ key }: { key: string | number }) => openStatus(String(key))">
                <a-menu-item v-for="status in p.nextStatuses" :key="status">{{ projectStatusLabel(status) }}</a-menu-item>
              </a-menu>
            </template>
          </a-dropdown>
          <a-button v-if="p.canWrite && p.status !== 'closed'" @click="editOpen = true">編輯</a-button>
          <a-button v-if="p.canDelete" danger @click="confirmDelete">刪除</a-button>
        </a-space>
      </div>
      <a-alert v-if="!p.canWrite" type="info" show-icon message="您對此專案只有檢視權限。" style="margin: 12px 0 0" />
      <a-descriptions :column="{ xs: 1, sm: 2, lg: 3 }" size="small" class="info">
        <a-descriptions-item label="客戶">{{ p.client.code }} {{ p.client.name }}</a-descriptions-item>
        <a-descriptions-item label="部門">{{ p.departmentName ?? '—' }}</a-descriptions-item>
        <a-descriptions-item label="工期">{{ p.startDate ?? '—' }} ~ {{ p.endDate ?? '—' }}</a-descriptions-item>
        <a-descriptions-item label="預估金額（未稅）">{{ formatMoney(p.expectedAmount) }}</a-descriptions-item>
        <a-descriptions-item label="成交金額（未稅）">{{ formatMoney(p.contractAmount) }}</a-descriptions-item>
        <a-descriptions-item label="成交金額（含稅）">{{ formatMoney(p.contractTotal) }}</a-descriptions-item>
        <a-descriptions-item label="成交時間">{{ formatDateTime(p.wonAt) }}</a-descriptions-item>
        <a-descriptions-item label="建立時間">{{ formatDateTime(p.createdAt) }}</a-descriptions-item>
        <a-descriptions-item label="最後更新">{{ formatDateTime(p.updatedAt) }}</a-descriptions-item>
        <a-descriptions-item v-if="can('followups', 'read')" label="下次聯絡">
          <template v-if="p.nextFollowUpOn">
            {{ p.nextFollowUpOn }}
            <a-tag v-if="due.state === 'overdue'" color="red">逾期 {{ -due.days }} 天</a-tag>
            <a-tag v-else-if="due.state === 'today'" color="orange">今天</a-tag>
            <a-tag v-if="(p.pendingFollowUps ?? 0) > 1">共 {{ p.pendingFollowUps }} 件待處理</a-tag>
          </template>
          <span v-else>—</span>
        </a-descriptions-item>
        <a-descriptions-item v-if="p.summary.orderTotal !== null" label="訂單金額（含稅）">{{ formatMoney(p.summary.orderTotal) }}</a-descriptions-item>
        <a-descriptions-item v-if="p.summary.invoicedTotal !== null" label="已開票 ／ 已收款">
          {{ formatMoney(p.summary.invoicedTotal) }} ／ {{ formatMoney(p.summary.paidTotal) }}
          <a-tag v-if="(p.summary.invoicedTotal ?? 0) > (p.summary.paidTotal ?? 0)" color="orange">未收 {{ formatMoney((p.summary.invoicedTotal ?? 0) - (p.summary.paidTotal ?? 0)) }}</a-tag>
        </a-descriptions-item>
        <a-descriptions-item v-if="p.summary.activeWarranties !== null" label="保固中">{{ p.summary.activeWarranties }} 件</a-descriptions-item>
        <a-descriptions-item v-if="p.description" label="說明" :span="3"><span class="pre">{{ p.description }}</span></a-descriptions-item>
      </a-descriptions>
    </a-card>

    <a-card :bordered="false">
      <a-tabs v-model:active-key="activeTab">
        <a-tab-pane key="members" :tab="`成員（${p.members.length + 1}）`">
          <div class="tab-toolbar">
            <a-button v-if="p.canManageMembers" @click="membersOpen = true">管理成員</a-button>
          </div>
          <a-list :data-source="[{ userId: p.owner.id, displayName: p.owner.displayName, projectRole: 'owner', addedAt: p.createdAt }, ...p.members]">
            <template #renderItem="{ item }">
              <a-list-item>
                <a-list-item-meta :title="item.displayName" :description="item.departmentName" />
                <a-tag :color="item.projectRole === 'owner' ? 'gold' : item.projectRole === 'viewer' ? 'default' : 'blue'">{{ PROJECT_ROLES[item.projectRole] }}</a-tag>
              </a-list-item>
            </template>
          </a-list>
        </a-tab-pane>
        <a-tab-pane key="history" tab="狀態紀錄">
          <ol class="history" :style="historyVars">
            <li v-for="(entry, index) in p.history" :key="index" class="entry" :class="{ current: index === 0 }">
              <span class="rail"><span class="dot" /></span>
              <div class="entry-body">
                <span class="status-col">
                  <a-tooltip :title="entry.fromStatus ? `${projectStatusLabel(entry.fromStatus)} → ${projectStatusLabel(entry.toStatus)}` : `建立為${projectStatusLabel(entry.toStatus)}`">
                    <span class="pill">{{ projectStatusLabel(entry.toStatus) }}</span>
                  </a-tooltip>
                </span>
                <span class="when">{{ dayjs(entry.changedAt).format('YYYY-MM-DD HH:mm') }} · <b>{{ entry.changedBy }}</b></span>
                <span v-if="entry.reason" class="reason">原因：{{ entry.reason }}</span>
              </div>
            </li>
          </ol>
        </a-tab-pane>
        <a-tab-pane v-if="can('followups', 'read')" key="followups" tab="跟進紀錄">
          <ProjectFollowUpsTab :project="p" />
        </a-tab-pane>
        <a-tab-pane v-if="can('quotes', 'read')" key="quotes" tab="報價單">
          <ProjectQuotesTab :project="p" />
        </a-tab-pane>
        <a-tab-pane v-if="can('orders', 'read')" key="orders" tab="訂單">
          <ProjectOrdersTab :project="p" @changed="project.refetch()" />
        </a-tab-pane>
        <a-tab-pane v-if="can('orders', 'read')" key="shipments" tab="出貨單">
          <ProjectShipmentsTab :project="p" @changed="project.refetch()" />
        </a-tab-pane>
        <a-tab-pane v-if="can('invoices', 'read')" key="invoices" tab="發票">
          <ProjectInvoicesTab :project="p" @changed="project.refetch()" />
        </a-tab-pane>
        <a-tab-pane v-if="canOption('quotes', 'view_cost')" key="profit" tab="成本與損益">
          <ProjectProfitTab :project="p" />
        </a-tab-pane>
        <a-tab-pane v-if="can('warranties', 'read')" key="warranties" tab="保固書">
          <ProjectWarrantiesTab :project="p" @changed="project.refetch()" />
        </a-tab-pane>
        <a-tab-pane key="attachments" tab="專案附件">
          <AttachmentList owner-type="project" :owner-id="p.id" />
        </a-tab-pane>
      </a-tabs>
    </a-card>
  </a-space>

  <template v-if="p">
    <ProjectFormModal :open="editOpen" :project="p" @close="editOpen = false" @saved="project.refetch()" />
    <ProjectMembersModal :open="membersOpen" :project="p" @close="membersOpen = false" @saved="project.refetch()" />
    <a-modal
      :open="!!statusTarget"
      :title="`變更狀態為「${statusTarget ? projectStatusLabel(statusTarget) : ''}」`"
      :confirm-loading="statusSaving"
      ok-text="確認"
      @ok="submitStatus"
      @cancel="statusTarget = null"
    >
      <a-alert
        v-if="autoManaged"
        type="info"
        show-icon
        message="有保固書的專案，系統會依保固開始日、到期日與本票是否取回，自動調整為保固中、已過保或已結案。"
        class="status-hint"
      />
      <a-textarea v-model:value="statusReason" :rows="3" :placeholder="reasonRequired ? '請填寫原因（必填）' : '備註（選填）'" />
    </a-modal>
  </template>
</template>

<style scoped>
.status-hint {
  margin-bottom: 12px;
}
.header {
  display: flex;
  justify-content: space-between;
  gap: 16px;
  flex-wrap: wrap;
}
.no {
  color: #888;
  font-size: 13px;
}
h2 {
  margin: 2px 0 4px;
  font-size: 20px;
}
.sub {
  color: #666;
}
.info {
  margin-top: 16px;
}
.tab-toolbar {
  display: flex;
  justify-content: flex-end;
}
.pre {
  white-space: pre-wrap;
}
.history {
  list-style: none;
  margin: 0;
  padding: 0;
}
.entry {
  display: flex;
  align-items: stretch;
  border: 1px solid transparent;
  border-radius: var(--h-radius);
  padding: 0 16px;
}
.entry.current {
  background: var(--h-primary-bg);
  border-color: var(--h-primary-border);
}
/* 每列各畫上下兩段線，列高不同（原因換行）時線仍然連續。 */
.rail {
  position: relative;
  flex: 0 0 12px;
  display: flex;
  align-items: center;
}
.rail::before,
.rail::after {
  content: '';
  position: absolute;
  left: 5px;
  width: 2px;
  background: var(--h-line);
}
.rail::before {
  top: 0;
  height: 50%;
}
.rail::after {
  top: 50%;
  bottom: 0;
}
.entry:first-child .rail::before,
.entry:last-child .rail::after {
  display: none;
}
.dot {
  position: relative;
  z-index: 1;
  width: 12px;
  height: 12px;
  border-radius: 50%;
  background: var(--h-dot);
}
.current .dot {
  background: var(--h-primary);
  box-shadow: 0 0 0 4px color-mix(in srgb, var(--h-primary) 18%, transparent);
}
.entry-body {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 4px 24px;
  padding: 16px 0 16px 24px;
}
.status-col {
  flex: 0 0 96px;
}
.pill {
  display: inline-block;
  padding: 2px 14px;
  border: 1px solid var(--h-pill-border);
  border-radius: 999px;
  background: var(--h-pill-bg);
  color: var(--h-muted);
  font-size: 13px;
  line-height: 22px;
  white-space: nowrap;
}
.current .pill {
  background: var(--h-primary);
  border-color: var(--h-primary);
  color: #fff;
  font-weight: 500;
}
.when {
  flex: 0 0 210px;
  color: var(--h-muted);
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
}
.when b {
  color: var(--h-text);
  font-weight: 500;
}
.reason {
  flex: 1 1 240px;
  color: var(--h-muted);
}
</style>
