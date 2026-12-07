<script setup lang="ts">
/**
 * @component ProjectOrdersTab
 * 專案的客戶訂單（可多筆）。訂單一律從定案報價產生（完整複製報價，一份報價同時只能有一張有效訂單），
 * 不能手動新增；點單號開啟訂單內容（可修改訂單日期、自訂單號、狀態、備註）。展開列可管理訂單附件（例如客戶 PO 掃描檔）。
 */
import { reactive, ref } from 'vue';
import { message, Modal } from 'ant-design-vue';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/vue-query';
import DataTable, { type TableChange } from '@/app/components/DataTable.vue';
import { dataColumns } from '@/shared/table/data-table';
import AttachmentList from '@/app/components/AttachmentList.vue';
import CreateOrderModal from '@/app/components/CreateOrderModal.vue';
import OrderPreviewDrawer from '@/app/components/OrderPreviewDrawer.vue';
import QuotePreviewDrawer from '@/app/components/QuotePreviewDrawer.vue';
import type { ProjectDetail } from '@/shared/services/business-service';
import { deleteOrderApi, listOrdersApi, type Order, type OrderStatus } from '@/shared/services/document-service';
import { formatMoney } from '@/shared/types/business';

const props = defineProps<{ project: ProjectDetail }>();
const emit = defineEmits<{ changed: [] }>();
const queryClient = useQueryClient();
// 搜尋與分頁由後端處理：換頁、換每頁筆數都會重新向 API 取資料。
const paging = reactive({ page: 1, pageSize: 20 });
const orders = useQuery({
  queryKey: ['orders', props.project.id, paging],
  queryFn: () => listOrdersApi(props.project.id, { ...paging }),
  placeholderData: keepPreviousData,
});
function onTableChange(change: TableChange) {
  Object.assign(paging, { page: change.page, pageSize: change.pageSize });
}

const statusLabels: Record<OrderStatus, [string, string]> = {
  received: ['已接單', 'blue'],
  delivered: ['已出貨', 'green'],
  cancelled: ['已取消', 'default'],
};

const createOpen = ref(false);
const viewOrderId = ref<string | null>(null);
const previewQuoteId = ref<string | null>(null);

async function refresh() {
  await queryClient.invalidateQueries({ queryKey: ['orders', props.project.id] });
  emit('changed');
}

async function onCreated(order: { id: string }) {
  createOpen.value = false;
  await refresh();
  viewOrderId.value = order.id;
}

function remove(row: Order) {
  Modal.confirm({
    title: `刪除訂單 ${row.orderNo}？`,
    content: '刪除後這份定案報價可以重新產生訂單。',
    okType: 'danger',
    onOk: async () => {
      try {
        await deleteOrderApi(row.id);
        await refresh();
      } catch (error) {
        message.error((error as Error).message);
      }
    },
  });
}

const col = dataColumns<Order>();
const columns = [
  col.accessor('orderNo', { header: '訂單編號', meta: { width: 140 } }),
  col.accessor('customerPoNo', { header: '自訂單號', meta: { width: 140 } }),
  col.accessor('orderDate', { header: '訂單日期', meta: { width: 110 } }),
  col.accessor('quoteNo', { header: '來源報價', meta: { width: 160 } }),
  col.accessor('total', { header: '含稅合計', meta: { width: 120, align: 'right' } }),
  col.accessor('shippedAmount', { header: '已出貨／付款基準', meta: { width: 190, align: 'right' } }),
  col.accessor('status', { header: '狀態', meta: { width: 90 } }),
  col.accessor('attachmentCount', { header: '附件', meta: { width: 60 } }),
  col.display({ id: 'ops', header: '', meta: { width: 110 } }),
];
</script>

<template>
  <div class="toolbar">
    <span class="muted">訂單合計（不含已取消）：{{ formatMoney(orders.data.value?.activeTotal) }}</span>
    <a-button v-if="orders.data.value?.canCreate" type="primary" @click="createOpen = true">從報價產生訂單</a-button>
  </div>
  <DataTable
    :data="orders.data.value?.items ?? []"
    :columns="columns"
    row-key="id"
    size="small"
    :loading="orders.isFetching.value"
    :pagination="{ page: paging.page, pageSize: paging.pageSize, total: orders.data.value?.total ?? 0, showSizeChanger: true, showTotal: (t: number) => `共 ${t} 筆` }"
    :scroll-x="1060"
    @change="onTableChange"
  >
    <template #cell="{ columnId, record }">
      <template v-if="columnId === 'orderNo'"><a @click="viewOrderId = record.id">{{ record.orderNo }}</a></template>
      <template v-else-if="columnId === 'customerPoNo'">{{ record.customerPoNo || '—' }}</template>
      <template v-else-if="columnId === 'total'">{{ formatMoney(record.total) }}</template>
      <template v-else-if="columnId === 'shippedAmount'">
        <span class="nowrap">{{ formatMoney(record.shippedAmount) }} ／ {{ formatMoney(record.paymentBase) }}</span>
        <span class="muted nowrap">（{{ record.taxIncluded ? '含稅' : '未稅' }}）</span>
      </template>
      <template v-else-if="columnId === 'quoteNo'">
        <a v-if="record.quoteId" @click="previewQuoteId = record.quoteId">{{ record.quoteNo }}</a>
      </template>
      <template v-else-if="columnId === 'status'">
        <a-tag class="app-display-tag" :color="statusLabels[record.status as OrderStatus][1]">{{ statusLabels[record.status as OrderStatus][0] }}</a-tag>
      </template>
      <template v-else-if="columnId === 'ops'">
        <a-button type="link" size="small" @click="viewOrderId = record.id">查看</a-button>
        <a-button v-if="orders.data.value?.canDelete" type="link" size="small" danger @click="remove(record)">刪除</a-button>
      </template>
    </template>
    <template #expanded="{ record }">
      <AttachmentList owner-type="order" :owner-id="record.id" category="訂單" @changed="queryClient.invalidateQueries({ queryKey: ['orders', project.id] })" />
    </template>
    <template #empty><a-empty description="還沒有訂單；從定案報價產生" /></template>
  </DataTable>

  <CreateOrderModal :open="createOpen" :project-id="project.id" @close="createOpen = false" @created="onCreated" />
  <OrderPreviewDrawer :open="!!viewOrderId" :order-id="viewOrderId" :current-project-id="project.id" @close="viewOrderId = null" @changed="refresh" />
  <QuotePreviewDrawer :open="!!previewQuoteId" :quote-id="previewQuoteId" @close="previewQuoteId = null" />
</template>

<style scoped>
.toolbar {
  display: flex;
  justify-content: space-between;
  align-items: center;
  margin-bottom: 12px;
}
.muted {
  color: #8c8c8c;
}
/* 欄寬不夠時整段一起換行：金額一行、稅別標示（含稅／未稅）整組掉到下一行，不會在標示中間被切開。 */
.nowrap {
  display: inline-block;
  white-space: nowrap;
}
</style>
