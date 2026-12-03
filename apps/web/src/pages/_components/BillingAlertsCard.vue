<script setup lang="ts">
/**
 * @component BillingAlertsCard
 * 首頁「帳務提醒」：開票應等於已出貨。兩個頁籤分別列出已出貨尚未開票（待補開）與開票超過出貨（多開）的專案，
 * 金額為含稅，和專案「出貨／發票請款」頁籤同一套計算（逐張訂單計算、不跨訂單互抵）。
 * 清單的排序、搜尋與分頁都由後端處理；點專案名稱直接開該專案的請款頁籤。
 */
import { computed, reactive, ref, watch } from 'vue';
import { keepPreviousData, useQuery } from '@tanstack/vue-query';
import DataTable from '@/app/components/DataTable.vue';
import { dataColumns } from '@/shared/table/data-table';
import { listDashboardBillingAlertsApi, type DashboardBillingAlert, type DashboardSummary } from '@/shared/services/dashboard-service';
import { fullMoney } from '@/shared/utils/chart-theme';
import { withBasePath } from '@/shared/utils/base-path';

const props = defineProps<{
  /** Summary 帶回的合計 */
  totals: NonNullable<DashboardSummary['billingAlerts']>;
  departmentId?: string;
  ownerUserId?: string;
}>();

// 預設看比較常見的待補開；只有多開時直接切到多開。
const kind = ref<'pending' | 'over'>(props.totals.pendingTotal > 0 ? 'pending' : 'over');
const paging = reactive({ page: 1, pageSize: 5 });
watch(
  () => [kind.value, props.departmentId, props.ownerUserId],
  () => {
    paging.page = 1;
  },
);

const query = useQuery({
  queryKey: ['dashboard-billing-alerts', computed(() => ({ kind: kind.value, departmentId: props.departmentId, ownerUserId: props.ownerUserId })), paging],
  queryFn: () => listDashboardBillingAlertsApi({ kind: kind.value, departmentId: props.departmentId, ownerUserId: props.ownerUserId, page: paging.page, pageSize: paging.pageSize }),
  placeholderData: keepPreviousData,
});

const options = computed(() => [
  { value: 'pending', label: `待補開發票 ${fullMoney(props.totals.pendingTotal)}（${props.totals.pendingProjects} 案）` },
  { value: 'over', label: `多開發票 ${fullMoney(props.totals.overTotal)}（${props.totals.overProjects} 案）` },
]);

const col = dataColumns<DashboardBillingAlert>();
const columns = computed(() => [
  col.accessor('projectName', { header: '專案／客戶' }),
  col.accessor('ownerName', { header: '負責人', meta: { width: 100 } }),
  col.accessor('shipped', { header: '已出貨', meta: { width: 130, align: 'right' } }),
  col.accessor('invoiced', { header: '已開票', meta: { width: 130, align: 'right' } }),
  col.accessor('amount', { header: kind.value === 'over' ? '多開' : '待補開', meta: { width: 130, align: 'right' } }),
]);
</script>

<template>
  <a-card :bordered="false" title="帳務提醒（開票應等於出貨，含稅）">
    <a-segmented v-model:value="kind" :options="options" class="kinds" />
    <p class="hint">
      <template v-if="kind === 'pending'">已出貨但還沒開發票的金額，請安排補開。</template>
      <template v-else>開票超過已出貨的金額：預開的發票等後續出貨沖抵，重複或開錯的請作廢重開。</template>
    </p>
    <DataTable
      :data="query.data.value?.items ?? []"
      :columns="columns"
      row-key="projectId"
      size="small"
      :scroll-x="640"
      :loading="query.isFetching.value"
      :pagination="{ page: paging.page, pageSize: paging.pageSize, total: query.data.value?.total ?? 0 }"
      @change="(state) => Object.assign(paging, { page: state.page, pageSize: state.pageSize })"
    >
      <template #cell="{ columnId, record }">
        <template v-if="columnId === 'projectName'">
          <a :href="withBasePath(`/projects/detail?id=${record.projectId}&tab=billing`)">{{ record.projectName }}</a>
          <div class="muted">{{ record.projectNo }} · {{ record.clientName }}</div>
        </template>
        <template v-else-if="columnId === 'ownerName'">{{ record.ownerName ?? '—' }}</template>
        <template v-else-if="columnId === 'shipped' || columnId === 'invoiced'">{{ fullMoney(record[columnId]) }}</template>
        <template v-else-if="columnId === 'amount'">
          <strong :class="kind === 'over' ? 'over' : 'pending'">{{ fullMoney(record.amount) }}</strong>
        </template>
      </template>
      <template #empty><a-empty :description="kind === 'over' ? '沒有多開發票的專案' : '沒有待補開發票的專案'" /></template>
    </DataTable>
  </a-card>
</template>

<style scoped>
.kinds {
  margin-bottom: 8px;
}
.hint {
  margin: 0 0 10px;
  color: #8c8c8c;
  font-size: 12px;
}
.muted {
  color: #999;
  font-size: 12px;
}
.pending {
  color: #ad4e00;
}
.over {
  color: #cf1322;
}
</style>
