<script setup lang="ts">
/**
 * @component OrderShipmentsSection
 * 選中訂單的「付款條件對應出貨單」區塊：
 * - 依選中訂單（及選填的付款條件期別）向後端分頁查詢出貨單。
 * - 清楚呈現每張出貨單分配到的期別明細、折算未稅／含稅金額、出貨狀態與 1 對多附件浮層。
 * - 訂單若為已取消狀態，自動停用新增出貨單按鈕並提示。
 */
import { computed, reactive, ref, watch } from 'vue';
import { message, Modal, theme } from 'ant-design-vue';
import { CarOutlined, DeleteOutlined, EditOutlined, PlusOutlined } from '@ant-design/icons-vue';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/vue-query';
import DataTable, { type TableChange } from '@/app/components/DataTable.vue';
import AttachmentCellPopover from '@/app/components/AttachmentCellPopover.vue';
import ShipmentPreviewModal from '@/app/components/ShipmentPreviewModal.vue';
import ShipmentFormModal from './ShipmentFormModal.vue';
import { dataColumns } from '@/shared/table/data-table';
import {
  deleteShipmentApi,
  listShipmentsApi,
  type Order,
  type OrderPaymentTerm,
  type Shipment,
} from '@/shared/services/document-service';
import { formatMoney } from '@/shared/types/business';

const props = defineProps<{
  projectId: string;
  order: Order;
  selectedTerm: OrderPaymentTerm | null;
}>();
const emit = defineEmits<{
  clearTerm: [];
  changed: [];
}>();

const queryClient = useQueryClient();
const paging = reactive({ page: 1, pageSize: 10 });

watch(
  () => [props.order.id, props.selectedTerm?.id],
  () => {
    paging.page = 1;
  },
);

const shipments = useQuery({
  queryKey: computed(() => ['shipments', props.projectId, props.order.id, props.selectedTerm?.id ?? 'all', paging.page, paging.pageSize]),
  queryFn: () =>
    listShipmentsApi(props.projectId, {
      orderId: props.order.id,
      orderPaymentTermId: props.selectedTerm?.id,
      page: paging.page,
      pageSize: paging.pageSize,
    }),
  placeholderData: keepPreviousData,
});

function onTableChange(change: TableChange) {
  Object.assign(paging, { page: change.page, pageSize: change.pageSize });
}

const statusLabels: Record<Shipment['status'], [string, string]> = {
  shipped: ['已出貨', 'blue'],
  delivered: ['已簽收', 'green'],
  cancelled: ['已取消', 'default'],
};

const modalOpen = ref(false);
const editingShipment = ref<Shipment | null>(null);
const previewShipmentId = ref<string | null>(null);

function openCreate() {
  editingShipment.value = null;
  modalOpen.value = true;
}

function openEdit(row: Shipment) {
  editingShipment.value = row;
  modalOpen.value = true;
}

async function refreshAll() {
  await Promise.all([
    queryClient.invalidateQueries({ queryKey: ['shipments', props.projectId] }),
    queryClient.invalidateQueries({ queryKey: ['order', props.order.id] }),
    queryClient.invalidateQueries({ queryKey: ['orders', props.projectId] }),
  ]);
  emit('changed');
}

function remove(row: Shipment) {
  Modal.confirm({
    title: `刪除出貨單 ${row.shipmentNo}？`,
    content: '刪除後將釋放該張出貨單佔用的付款條件額度。',
    okType: 'danger',
    okText: '刪除',
    cancelText: '取消',
    onOk: async () => {
      try {
        await deleteShipmentApi(row.id);
        message.success('已刪除出貨單');
        await refreshAll();
      } catch (error) {
        message.error((error as Error).message);
      }
    },
  });
}

const col = dataColumns<Shipment>();
const columns = [
  col.accessor('shipmentNo', { header: '出貨單號', meta: { width: 120 } }),
  col.accessor('shipDate', { header: '出貨日期 (營收月)', meta: { width: 125 } }),
  col.accessor('allocations', { header: '對應付款條件', meta: { width: 185 } }),
  col.accessor('netAmount', { header: '未稅金額', meta: { width: 105, align: 'right' } }),
  col.accessor('totalAmount', { header: '含稅金額', meta: { width: 105, align: 'right' } }),
  col.accessor('status', { header: '狀態', meta: { width: 82 } }),
  col.display({ id: 'attachments', header: '附件', meta: { width: 170 } }),
  col.display({ id: 'ops', header: '操作', meta: { width: 76, align: 'center' } }),
];

const { token } = theme.useToken();
const vars = computed(() => ({
  '--ss-border': token.value.colorBorderSecondary,
  '--ss-bg': token.value.colorBgContainer,
  '--ss-green': '#237804',
  '--ss-green-bg': '#f6ffed',
  '--ss-green-border': '#b7eb8f',
  '--ss-muted': token.value.colorTextSecondary,
  '--ss-primary': token.value.colorPrimary,
}));
</script>

<template>
  <section class="sec-card" :style="vars">
    <header class="sec-head">
      <div class="sec-title-group">
        <span class="sec-icon"><CarOutlined /></span>
        <h4>付款條件對應出貨單</h4>
        <span class="count-pill">{{ shipments.data.value?.total ?? 0 }} 張</span>
        <a-tag
          v-if="selectedTerm"
          color="processing"
          closable
          class="filter-tag"
          @close.prevent="emit('clearTerm')"
        >
          篩選：第 {{ selectedTerm.number }} 期「{{ selectedTerm.description }}」
        </a-tag>
      </div>
      <div>
        <a-tag v-if="order.status === 'cancelled'" color="default">訂單已取消，無法新增出貨單</a-tag>
        <a-button
          v-else-if="shipments.data.value?.canCreate"
          type="primary"
          size="small"
          @click="openCreate"
        >
          <PlusOutlined /> 新增出貨單
        </a-button>
      </div>
    </header>

    <DataTable
      :data="shipments.data.value?.items ?? []"
      :columns="columns"
      row-key="id"
      size="small"
      :loading="shipments.isFetching.value"
      :pagination="
        (shipments.data.value?.total ?? 0) > paging.pageSize
          ? { page: paging.page, pageSize: paging.pageSize, total: shipments.data.value?.total ?? 0, showSizeChanger: false, showTotal: (t: number) => `共 ${t} 張` }
          : false
      "
      :scroll-x="880"
      @change="onTableChange"
    >
      <template #cell="{ columnId, record }">
        <template v-if="columnId === 'shipmentNo'">
          <a :class="{ cancelled: record.status === 'cancelled' }" @click="previewShipmentId = record.id">{{ record.shipmentNo }}</a>
          <div v-if="record.receiverName || record.trackingNo" class="sub-meta">
            {{ [record.receiverName, record.trackingNo].filter(Boolean).join(' · ') }}
          </div>
        </template>
        <template v-else-if="columnId === 'allocations'">
          <div
            v-for="alloc in record.allocations"
            :key="alloc.orderPaymentTermId"
            class="alloc-line"
            :class="{ highlight: selectedTerm?.id === alloc.orderPaymentTermId, dimmed: record.status === 'cancelled' }"
          >
            <span class="term-no">#{{ alloc.number }}</span>
            <span class="term-desc">{{ alloc.description }}</span>
            <span class="num">{{ formatMoney(alloc.amount) }}</span>
          </div>
          <div v-if="record.status === 'cancelled'" class="sub-meta">已取消，不佔用額度</div>
        </template>
        <template v-else-if="columnId === 'netAmount'">
          <span class="num" :class="{ dimmed: record.status === 'cancelled' }">{{ formatMoney(record.netAmount) }}</span>
        </template>
        <template v-else-if="columnId === 'totalAmount'">
          <strong class="num" :class="{ dimmed: record.status === 'cancelled' }">{{ formatMoney(record.totalAmount) }}</strong>
        </template>
        <template v-else-if="columnId === 'status'">
          <a-tag :color="statusLabels[record.status][1]">{{ statusLabels[record.status][0] }}</a-tag>
        </template>
        <template v-else-if="columnId === 'attachments'">
          <AttachmentCellPopover
            owner-type="shipment"
            :owner-id="record.id"
            :attachments="record.attachments"
            :can-upload="!!shipments.data.value?.canUpdate"
            :can-download="!!shipments.data.value?.canDownloadAttachment"
            category="簽收單"
            @changed="refreshAll"
          />
        </template>
        <template v-else-if="columnId === 'ops'">
          <div class="ops">
            <a-tooltip v-if="shipments.data.value?.canUpdate" title="編輯出貨單">
              <a-button type="text" size="small" aria-label="編輯出貨單" @click="openEdit(record)"><EditOutlined /></a-button>
            </a-tooltip>
            <a-tooltip v-if="shipments.data.value?.canDelete" title="刪除出貨單">
              <a-button type="text" size="small" danger aria-label="刪除出貨單" @click="remove(record)"><DeleteOutlined /></a-button>
            </a-tooltip>
          </div>
        </template>
      </template>
      <template #empty>
        <div class="empty-msg">
          {{ selectedTerm ? `第 ${selectedTerm.number} 期「${selectedTerm.description}」尚未有對應出貨單` : '尚未新增出貨單' }}
        </div>
      </template>
    </DataTable>

    <ShipmentFormModal
      :open="modalOpen"
      :project-id="projectId"
      :order="order"
      :shipment="editingShipment"
      :preferred-term-id="selectedTerm?.id"
      @close="modalOpen = false"
      @saved="emit('changed')"
      @changed="refreshAll"
    />
    <ShipmentPreviewModal :open="!!previewShipmentId" :shipment-id="previewShipmentId" @close="previewShipmentId = null" />
  </section>
</template>

<style scoped>
.sec-card {
  border: 1px solid var(--ss-border);
  border-radius: 10px;
  background: var(--ss-bg);
  padding: 14px 16px;
  min-width: 0;
}
.sec-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
  margin-bottom: 12px;
}
.sec-title-group {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}
.sec-icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 26px;
  height: 26px;
  border-radius: 6px;
  background: var(--ss-green-bg);
  color: var(--ss-green);
  border: 1px solid var(--ss-green-border);
}
h4 {
  margin: 0;
  font-size: 15px;
  font-weight: 600;
}
.count-pill {
  padding: 1px 8px;
  border-radius: 999px;
  background: var(--ss-green-bg);
  color: var(--ss-green);
  border: 1px solid var(--ss-green-border);
  font-size: 12px;
  font-weight: 500;
}
.filter-tag {
  margin: 0;
}
.alloc-line {
  display: flex;
  align-items: center;
  gap: 5px;
  font-size: 12px;
  line-height: 1.65;
}
.alloc-line.highlight {
  color: var(--ss-primary);
  font-weight: 600;
}
.term-no {
  padding: 0 4px;
  border-radius: 4px;
  background: rgba(0, 0, 0, 0.04);
  font-size: 11px;
  font-variant-numeric: tabular-nums;
}
.term-desc {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.sub-meta {
  color: var(--ss-muted);
  font-size: 11px;
  margin-top: 2px;
}
.cancelled {
  text-decoration: line-through;
  color: var(--ss-muted);
}
.dimmed {
  color: var(--ss-muted);
  text-decoration: line-through;
}
.num {
  font-variant-numeric: tabular-nums;
}
.ops {
  display: inline-flex;
  align-items: center;
  gap: 2px;
}
.empty-msg {
  padding: 14px 0;
  color: var(--ss-muted);
  font-size: 13px;
}
</style>
