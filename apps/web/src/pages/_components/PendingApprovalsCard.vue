<script setup lang="ts">
/**
 * @component PendingApprovalsCard
 * 老闆首頁「待核准報價」快捷工作台：顯示等待核准的最新版報價（含金額、折讓、毛利率與低於成本警示），
 * 支援直接核准或填寫退回原因，核准／退回皆複用既有的 transitionQuoteApi 安全邊界。
 */
import { computed, reactive, ref, watch } from 'vue';
import { message } from 'ant-design-vue';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/vue-query';
import dayjs from 'dayjs';
import DataTable from '@/app/components/DataTable.vue';
import { dataColumns } from '@/shared/table/data-table';
import { listDashboardPendingApprovalsApi, type DashboardPendingApproval } from '@/shared/services/dashboard-service';
import { transitionQuoteApi } from '@/shared/services/quote-service';
import { fullMoney } from '@/shared/utils/chart-theme';
import { withBasePath } from '@/shared/utils/base-path';

const props = defineProps<{
  departmentId?: string;
  ownerUserId?: string;
}>();

const queryClient = useQueryClient();
const paging = reactive({ page: 1, pageSize: 5 });
const actingId = ref<string | null>(null);
const returnModal = reactive({ open: false, quote: null as DashboardPendingApproval | null, reason: '' });

watch(
  () => [props.departmentId, props.ownerUserId],
  () => {
    paging.page = 1;
  },
);

const query = useQuery({
  queryKey: ['dashboard-pending-approvals', computed(() => ({ departmentId: props.departmentId, ownerUserId: props.ownerUserId })), paging],
  queryFn: () => listDashboardPendingApprovalsApi({ departmentId: props.departmentId, ownerUserId: props.ownerUserId, page: paging.page, pageSize: paging.pageSize }),
  placeholderData: keepPreviousData,
});

const canViewCost = computed(() => query.data.value?.canViewCost ?? false);
const totalCount = computed(() => query.data.value?.total ?? 0);

const col = dataColumns<DashboardPendingApproval>();
const columns = computed(() => [
  col.accessor('quoteNo', { header: '報價單號', meta: { width: 155 } }),
  col.accessor('projectName', { header: '專案／客戶' }),
  col.accessor('submittedByName', { header: '送審人／時間', meta: { width: 140 } }),
  col.accessor('total', { header: '報價總計', meta: { width: 130, align: 'right' } }),
  ...(canViewCost.value ? [col.display({ id: 'margin', header: '毛利／毛利率', meta: { width: 150, align: 'right' } })] : []),
  col.display({ id: 'actions', header: '簽核操作', meta: { width: 165, align: 'right' } }),
]);

function invalidateAll() {
  queryClient.invalidateQueries({ queryKey: ['dashboard-pending-approvals'] });
  queryClient.invalidateQueries({ queryKey: ['dashboard'] });
}

async function approveQuote(quote: DashboardPendingApproval) {
  actingId.value = quote.id;
  try {
    await transitionQuoteApi(quote.id, 'approve');
    message.success(`已核准 ${quote.quoteNo}（第 ${quote.revisionNo} 版）`);
    invalidateAll();
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    actingId.value = null;
  }
}

function openReturn(quote: DashboardPendingApproval) {
  returnModal.quote = quote;
  returnModal.reason = '';
  returnModal.open = true;
}

async function confirmReturn() {
  if (!returnModal.quote) return;
  const reason = returnModal.reason.trim();
  if (!reason) {
    message.warning('請輸入退回原因。');
    return;
  }
  actingId.value = returnModal.quote.id;
  try {
    await transitionQuoteApi(returnModal.quote.id, 'return', reason);
    message.success(`已退回 ${returnModal.quote.quoteNo}`);
    returnModal.open = false;
    returnModal.quote = null;
    invalidateAll();
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    actingId.value = null;
  }
}
</script>

<template>
  <a-card :bordered="false">
    <template #title>
      <a-space :size="8">
        <span>待核准報價</span>
        <a-badge :count="totalCount" :number-style="{ backgroundColor: totalCount > 0 ? '#fa541c' : '#8c8c8c' }" />
      </a-space>
    </template>
    <template #extra>
      <a :href="withBasePath('/quotes')">前往報價單列表</a>
    </template>
    <DataTable
      :data="query.data.value?.items ?? []"
      :columns="columns"
      row-key="id"
      size="small"
      :scroll-x="780"
      :loading="query.isFetching.value"
      :pagination="{ page: paging.page, pageSize: paging.pageSize, total: totalCount }"
      @change="(state) => Object.assign(paging, { page: state.page, pageSize: state.pageSize })"
    >
      <template #cell="{ columnId, record }">
        <template v-if="columnId === 'quoteNo'">
          <a :href="withBasePath(`/quotes/edit?id=${record.id}`)">{{ record.quoteNo }}</a>
          <a-tag class="app-display-tag" style="margin-left: 4px">v{{ record.revisionNo }}</a-tag>
          <div v-if="record.title" class="muted">{{ record.title }}</div>
        </template>
        <template v-else-if="columnId === 'projectName'">
          <a :href="withBasePath(`/projects/detail?id=${record.projectId}`)">{{ record.projectName }}</a>
          <div class="muted">{{ record.clientName }}</div>
        </template>
        <template v-else-if="columnId === 'submittedByName'">
          <div>{{ record.submittedByName ?? '—' }}</div>
          <div class="muted">{{ record.submittedAt ? dayjs(record.submittedAt).format('MM/DD HH:mm') : '—' }}</div>
        </template>
        <template v-else-if="columnId === 'total'">
          <div><strong>{{ fullMoney(record.total) }}</strong></div>
          <div v-if="record.discountAmount > 0" class="muted">折讓 {{ fullMoney(record.discountAmount) }}</div>
        </template>
        <template v-else-if="columnId === 'margin'">
          <div>
            {{ fullMoney(record.grossMargin) }}
            <a-tag class="app-display-tag" v-if="record.grossMarginRate !== null" :color="record.grossMarginRate < 15 ? 'red' : record.grossMarginRate < 25 ? 'orange' : 'green'" style="margin-left: 4px">
              {{ record.grossMarginRate }}%
            </a-tag>
          </div>
          <a-tag class="app-display-tag" v-if="record.hasBelowCostItem" color="error" style="margin-top: 2px">含低於成本品項</a-tag>
        </template>
        <template v-else-if="columnId === 'actions'">
          <a-space :size="4">
            <a-popconfirm :title="`確定核准 ${record.quoteNo}？`" @confirm="approveQuote(record)">
              <a-button type="primary" size="small" :loading="actingId === record.id">核准</a-button>
            </a-popconfirm>
            <a-button size="small" danger :disabled="actingId === record.id" @click="openReturn(record)">退回</a-button>
          </a-space>
        </template>
      </template>
      <template #empty><a-empty description="目前沒有待核准的報價單" /></template>
    </DataTable>

    <a-modal
      v-model:open="returnModal.open"
      :title="`退回報價單 ${returnModal.quote?.quoteNo ?? ''}`"
      ok-text="確定退回"
      ok-type="danger"
      :confirm-loading="actingId !== null"
      @ok="confirmReturn"
    >
      <a-textarea v-model:value="returnModal.reason" :rows="3" :maxlength="500" placeholder="請填寫退回修改原因（例如：折讓過高、條款需補充）" />
    </a-modal>
  </a-card>
</template>

<style scoped>
.muted {
  color: #8c8c8c;
  font-size: 12px;
}
</style>
