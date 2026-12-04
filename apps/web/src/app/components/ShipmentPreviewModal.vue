<script setup lang="ts">
/**
 * @component ShipmentPreviewModal
 * 出貨單內容（彈窗）：表頭、對訂單各期付款條件的分配金額與附件，供訂單內容的付款條件展開列、
 * 出貨單表單裡「已開立的出貨單」點開對照使用；這裡只查看，修改請到專案的「出貨／發票請款」分頁。
 *
 * 附件區沿用 AttachmentList，能否下載、上傳、刪除由 API 依權限決定。
 */
import { computed } from 'vue';
import { useQuery } from '@tanstack/vue-query';
import AttachmentList from '@/app/components/AttachmentList.vue';
import DataTable from '@/app/components/DataTable.vue';
import { dataColumns } from '@/shared/table/data-table';
import { getShipmentApi, type ShipmentDetail } from '@/shared/services/document-service';
import { formatMoney } from '@/shared/types/business';

const props = defineProps<{ open: boolean; shipmentId?: string | null }>();
const emit = defineEmits<{ close: [] }>();

const shipment = useQuery({
  queryKey: computed(() => ['shipment', props.shipmentId]),
  queryFn: () => getShipmentApi(props.shipmentId!),
  enabled: computed(() => props.open && !!props.shipmentId),
});

const statusLabels: Record<ShipmentDetail['status'], [string, string]> = {
  shipped: ['已出貨', 'blue'],
  delivered: ['已簽收', 'green'],
  cancelled: ['已取消', 'default'],
};

const col = dataColumns<ShipmentDetail['allocations'][number]>();
const columns = [
  col.accessor('number', { header: '期', meta: { width: 44, align: 'center' } }),
  col.accessor('description', { header: '付款條件' }),
  col.accessor('deliveryTerms', { header: '交貨條件' }),
  col.accessor('termAmount', { header: '該期金額', meta: { width: 100, align: 'right' } }),
  col.accessor('amount', { header: '本張分配', meta: { width: 100, align: 'right' } }),
];
</script>

<template>
  <a-modal :open="open" title="出貨單內容" :width="720" :footer="null" @cancel="emit('close')">
    <a-spin :spinning="shipment.isFetching.value && !shipment.data.value">
      <template v-if="shipment.data.value">
        <a-descriptions :column="2" size="small" bordered>
          <a-descriptions-item label="出貨單號">{{ shipment.data.value.shipmentNo }}</a-descriptions-item>
          <a-descriptions-item label="狀態">
            <a-tag class="app-display-tag" :color="statusLabels[shipment.data.value.status]?.[1]">{{ statusLabels[shipment.data.value.status]?.[0] ?? shipment.data.value.status }}</a-tag>
          </a-descriptions-item>
          <a-descriptions-item label="出貨日期">{{ shipment.data.value.shipDate }}</a-descriptions-item>
          <a-descriptions-item label="對應訂單">{{ shipment.data.value.orderNo ?? '—' }}</a-descriptions-item>
          <a-descriptions-item label="收貨人">{{ shipment.data.value.receiverName || '—' }}</a-descriptions-item>
          <a-descriptions-item label="物流單號">{{ shipment.data.value.trackingNo || '—' }}</a-descriptions-item>
          <a-descriptions-item label="送貨地址" :span="2">{{ shipment.data.value.deliveryAddress || '—' }}</a-descriptions-item>
          <a-descriptions-item label="備註" :span="2"><span class="pre">{{ shipment.data.value.note || '—' }}</span></a-descriptions-item>
        </a-descriptions>

        <h4 class="section">對應的付款條件（出貨金額合計 {{ formatMoney(shipment.data.value.amount) }}）</h4>
        <p v-if="shipment.data.value.status === 'cancelled'" class="muted">這張出貨單已取消，分配金額不佔用付款條件的額度。</p>
        <DataTable :data="shipment.data.value.allocations" :columns="columns" row-key="orderPaymentTermId" size="small" :scroll-x="560" empty-text="沒有分配付款條件">
          <template #cell="{ columnId, record }">
            <template v-if="columnId === 'deliveryTerms'"><span class="pre">{{ record.deliveryTerms || '—' }}</span></template>
            <template v-else-if="columnId === 'termAmount' || columnId === 'amount'">{{ formatMoney(record[columnId as 'amount']) }}</template>
          </template>
        </DataTable>

        <h4 class="section">附件</h4>
        <AttachmentList owner-type="shipment" :owner-id="shipment.data.value.id" category="簽收單" />
      </template>
      <a-empty v-else-if="!shipment.isFetching.value" description="找不到這張出貨單" />
    </a-spin>
  </a-modal>
</template>

<style scoped>
.section {
  margin: 16px 0 8px;
  font-weight: 600;
}
.muted {
  color: #8c8c8c;
  font-size: 12px;
  margin: 0 0 8px;
}
.pre {
  white-space: pre-wrap;
}
</style>
