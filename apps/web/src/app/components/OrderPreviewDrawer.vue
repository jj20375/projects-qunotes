<script setup lang="ts">
/**
 * @component OrderPreviewDrawer
 * 訂單內容（側邊抽屜）：由定案報價產生的訂單快照，版面沿用報價單，表頭以「訂單日期」取代報價日期與有效期限。
 *
 * - 顯示客戶資料、明細、金額、付款條件（每期金額、已出貨分配、餘額、交貨條件）與底下出貨單／發票統計。
 * - 付款條件每期可展開，列出分到這一期的出貨單；點單號開出貨單內容彈窗（ShipmentPreviewModal）。
 * - 明細與付款條件鎖定；有權限時可在這裡修改訂單表頭（訂單日期、自訂單號、狀態、備註）。
 * - 開立發票、建立出貨單選對應訂單時，也用這個抽屜確認訂單內容；來源報價可再開報價預覽（QuotePreviewDrawer）。
 */
import { computed, reactive, ref } from 'vue';
import dayjs, { type Dayjs } from 'dayjs';
import { message } from 'ant-design-vue';
import { useQuery, useQueryClient } from '@tanstack/vue-query';
import DataTable from '@/app/components/DataTable.vue';
import QuotePreviewDrawer from '@/app/components/QuotePreviewDrawer.vue';
import ShipmentPreviewModal from '@/app/components/ShipmentPreviewModal.vue';
import TermsEditor from '@/app/components/TermsEditor.vue';
import { dataColumns } from '@/shared/table/data-table';
import { getOrderApi, updateOrderApi, type OrderItem, type OrderPaymentTerm, type OrderStatus } from '@/shared/services/document-service';
import { formatMoney } from '@/shared/types/business';
import { withBasePath } from '@/shared/utils/base-path';

const props = defineProps<{ open: boolean; orderId?: string | null; currentProjectId?: string }>();
const emit = defineEmits<{ close: []; changed: [] }>();
const queryClient = useQueryClient();

const order = useQuery({
  queryKey: computed(() => ['order', props.orderId]),
  queryFn: () => getOrderApi(props.orderId!),
  enabled: computed(() => props.open && !!props.orderId),
});
const o = computed(() => order.data.value);
const previewQuoteId = ref<string | null>(null);
const previewShipmentId = ref<string | null>(null);

const statusLabels: Record<OrderStatus, [string, string]> = {
  received: ['已接單', 'blue'],
  in_progress: ['處理中', 'processing'],
  delivered: ['已交貨', 'green'],
  cancelled: ['已取消', 'default'],
};
const sameProject = computed(() => !!o.value && o.value.project.id === props.currentProjectId);
/** 尚未開立發票的含稅金額（對訂單總額）；開票超過訂單總額時為負數，顯示成 0 並另外提示。出貨與多開的核對在專案的「出貨／發票請款」頁籤。 */
const uninvoiced = computed(() => (o.value ? o.value.total - o.value.invoicedAmount : 0));
const taxLabel = computed(() => {
  if (!o.value) return '';
  if (o.value.taxType === 'zero') return '零稅率';
  if (o.value.taxType === 'exempt') return '免稅';
  return `${o.value.taxIncluded ? '內含' : '外加'} ${o.value.taxRate}%`;
});
const baseLabel = computed(() => (o.value?.taxIncluded ? '含稅' : '未稅'));

type ItemRow = OrderItem & { no: number | null };
// 明細隨訂單一次載入（不是列表 API），直接顯示；分段標題列不編號。
const itemRows = computed<ItemRow[]>(() => {
  let no = 0;
  return (o.value?.items ?? []).map((item) => ({ ...item, no: item.lineType === 'item' ? ++no : null }));
});
const itemCol = dataColumns<ItemRow>();
const itemColumns = [
  itemCol.accessor('no', { header: '項次', meta: { width: 56, align: 'center' } }),
  itemCol.accessor('name', { header: '品名' }),
  itemCol.accessor('spec', { header: '規格', meta: { width: 140 } }),
  itemCol.accessor('unit', { header: '單位', meta: { width: 60 } }),
  itemCol.accessor('quantity', { header: '數量', meta: { width: 70, align: 'right' } }),
  itemCol.accessor('unitPrice', { header: '單價', meta: { width: 100, align: 'right' } }),
  itemCol.accessor('amount', { header: '金額', meta: { width: 110, align: 'right' } }),
];

const termCol = dataColumns<OrderPaymentTerm>();
const termColumns = [
  termCol.accessor('number', { header: '期', meta: { width: 44, align: 'center' } }),
  termCol.accessor('description', { header: '付款條件' }),
  termCol.accessor('deliveryTerms', { header: '交貨條件' }),
  termCol.accessor('amount', { header: '金額', meta: { width: 100, align: 'right' } }),
  termCol.accessor('allocated', { header: '已出貨', meta: { width: 100, align: 'right' } }),
  termCol.accessor('shipmentCount', { header: '出貨單', meta: { width: 70, align: 'center' } }),
  termCol.accessor('remaining', { header: '餘額', meta: { width: 100, align: 'right' } }),
];

const shipmentStatusLabels: Record<string, [string, string]> = {
  shipped: ['已出貨', 'blue'],
  delivered: ['已簽收', 'green'],
  cancelled: ['已取消', 'default'],
};

const editing = ref(false);
const saving = ref(false);
const form = reactive<{ date: Dayjs; customerPoNo: string; status: OrderStatus; note: string }>({ date: dayjs(), customerPoNo: '', status: 'received', note: '' });

function startEdit() {
  if (!o.value) return;
  Object.assign(form, { date: dayjs(o.value.orderDate), customerPoNo: o.value.customerPoNo ?? '', status: o.value.status, note: o.value.note ?? '' });
  editing.value = true;
}

async function saveHeader() {
  if (!o.value) return;
  saving.value = true;
  try {
    await updateOrderApi(o.value.id, { orderDate: form.date.format('YYYY-MM-DD'), customerPoNo: form.customerPoNo.trim() || null, status: form.status, note: form.note.trim() || null });
    message.success('訂單已更新');
    editing.value = false;
    await queryClient.invalidateQueries({ queryKey: ['order', o.value.id] });
    emit('changed');
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <a-drawer :open="open" :width="860" title="訂單內容" @close="emit('close')">
    <a-spin :spinning="order.isFetching.value">
      <template v-if="o">
        <div class="head">
          <div>
            <div class="no">
              {{ o.orderNo }}
              <a-tag class="app-display-tag" :color="statusLabels[o.status]?.[1]">{{ statusLabels[o.status]?.[0] ?? o.status }}</a-tag>
            </div>
            <div class="muted">
              {{ o.project.projectNo }} {{ o.project.name }}
              <a-tag class="app-display-tag" v-if="!sameProject && currentProjectId" color="orange">其他專案</a-tag>
            </div>
          </div>
          <a-space>
            <a-button v-if="o.canUpdate && !editing" @click="startEdit">修改訂單資料</a-button>
            <a-button v-if="!sameProject" :href="withBasePath(`/projects/detail?id=${o.project.id}`)" target="_blank">開啟這個專案</a-button>
          </a-space>
        </div>

        <a-card v-if="editing" size="small" class="gap" title="修改訂單資料（明細與付款條件已鎖定）">
          <a-form layout="vertical">
            <a-row :gutter="12">
              <a-col :span="8"><a-form-item label="訂單日期" required><a-date-picker v-model:value="form.date" :allow-clear="false" style="width: 100%" /></a-form-item></a-col>
              <a-col :span="8"><a-form-item label="自訂單號"><a-input v-model:value="form.customerPoNo" :maxlength="100" /></a-form-item></a-col>
              <a-col :span="8">
                <a-form-item label="狀態">
                  <a-select v-model:value="form.status" :options="Object.entries(statusLabels).map(([value, [label]]) => ({ value, label }))" />
                </a-form-item>
              </a-col>
              <a-col :span="24"><a-form-item label="備註"><a-textarea v-model:value="form.note" :rows="2" /></a-form-item></a-col>
            </a-row>
            <a-space>
              <a-button type="primary" :loading="saving" @click="saveHeader">儲存</a-button>
              <a-button @click="editing = false">取消</a-button>
            </a-space>
          </a-form>
        </a-card>

        <a-descriptions :column="{ xs: 1, sm: 2 }" size="small" bordered class="gap">
          <a-descriptions-item label="案名" :span="2">{{ o.title || '—' }}</a-descriptions-item>
          <a-descriptions-item label="客戶">{{ o.clientName }}</a-descriptions-item>
          <a-descriptions-item label="統一編號">{{ o.clientTaxId || '—' }}</a-descriptions-item>
          <a-descriptions-item label="聯絡人">{{ o.contactName || '—' }}</a-descriptions-item>
          <a-descriptions-item label="訂單日期">{{ o.orderDate }}</a-descriptions-item>
          <a-descriptions-item label="自訂單號">{{ o.customerPoNo || '—' }}</a-descriptions-item>
          <a-descriptions-item label="來源報價">
            <template v-if="o.quoteId">
              {{ o.quoteNo }}
              <a-button type="link" size="small" @click="previewQuoteId = o.quoteId">查看報價</a-button>
            </template>
            <template v-else>—</template>
          </a-descriptions-item>
          <a-descriptions-item label="稅別">{{ taxLabel }}</a-descriptions-item>
          <a-descriptions-item v-if="o.note" label="備註"><span class="pre">{{ o.note }}</span></a-descriptions-item>
        </a-descriptions>

        <DataTable :data="itemRows" :columns="itemColumns" row-key="id" size="small" :scroll-x="640" class="gap" empty-text="沒有明細">
          <template #cell="{ columnId, record }">
            <template v-if="columnId === 'name'">
              <strong v-if="record.lineType !== 'item'">{{ record.name }}</strong>
              <template v-else>{{ record.name }}</template>
            </template>
            <template v-else-if="columnId === 'unitPrice' || columnId === 'amount'">
              {{ record.lineType === 'item' ? formatMoney(record[columnId as 'amount']) : '' }}
            </template>
            <template v-else-if="columnId === 'quantity'">{{ record.lineType === 'item' ? record.quantity : '' }}</template>
          </template>
        </DataTable>

        <div class="totals">
          <div><span>小計</span>{{ formatMoney(o.subtotal) }}</div>
          <div v-if="o.discountAmount"><span>折扣</span>-{{ formatMoney(o.discountAmount) }}</div>
          <div><span>未稅金額</span>{{ formatMoney(o.amount) }}</div>
          <div><span>稅額</span>{{ formatMoney(o.taxAmount) }}</div>
          <div class="total"><span>總計（{{ o.currency }}）</span>{{ formatMoney(o.total) }}</div>
        </div>

        <h4 class="section">付款與交貨條件（金額為{{ baseLabel }}，出貨單依此分配）</h4>
        <DataTable :data="o.paymentSchedule" :columns="termColumns" row-key="id" size="small" :scroll-x="760" empty-text="沒有付款條件">
          <template #cell="{ columnId, record }">
            <template v-if="columnId === 'description'">
              {{ record.description }}<span v-if="record.inputMode === 'percent' && record.percent !== null" class="muted"> {{ record.percent }}%</span>
            </template>
            <template v-else-if="columnId === 'deliveryTerms'"><span class="pre">{{ record.deliveryTerms || '—' }}</span></template>
            <template v-else-if="columnId === 'amount' || columnId === 'allocated'">{{ formatMoney(record[columnId as 'amount']) }}</template>
            <template v-else-if="columnId === 'shipmentCount'">{{ record.shipmentCount }} 張</template>
            <template v-else-if="columnId === 'remaining'">
              <span :class="{ done: record.remaining === 0 }">{{ formatMoney(record.remaining) }}</span>
            </template>
          </template>
          <!-- 展開看這一期分給了哪幾張出貨單；已取消的列出但不佔額度。 -->
          <template #expanded="{ record }">
            <div v-if="record.shipments.length" class="term-shipments">
              <div v-for="line in record.shipments" :key="line.shipmentId" class="term-shipment" :class="{ muted: !line.counted }">
                <a class="ship-no" @click="previewShipmentId = line.shipmentId">{{ line.shipmentNo }}</a>
                <span>{{ line.shipDate }}</span>
                <a-tag class="app-display-tag" :color="shipmentStatusLabels[line.status]?.[1]">{{ shipmentStatusLabels[line.status]?.[0] ?? line.status }}</a-tag>
                <span class="amt">{{ formatMoney(line.amount) }}<span v-if="!line.counted">（不佔額度）</span></span>
              </div>
            </div>
            <span v-else class="muted">這一期還沒有出貨單</span>
          </template>
        </DataTable>

        <template v-if="o.terms">
          <h4 class="section">備註條款</h4>
          <TermsEditor :model-value="o.terms" readonly />
        </template>

        <h4 class="section">訂單底下</h4>
        <a-descriptions :column="2" size="small" bordered>
          <a-descriptions-item label="發票">{{ o.invoiceCount }} 張（{{ formatMoney(o.invoicedAmount) }}）</a-descriptions-item>
          <a-descriptions-item label="尚未開立">
            {{ formatMoney(Math.max(uninvoiced, 0)) }}
            <a-tag class="app-display-tag" v-if="uninvoiced < 0" color="red">開票超過訂單總額 {{ formatMoney(-uninvoiced) }}</a-tag>
          </a-descriptions-item>
          <a-descriptions-item label="出貨單">{{ o.shipmentCount }} 張</a-descriptions-item>
        </a-descriptions>
      </template>
      <a-empty v-else-if="!order.isFetching.value" description="找不到訂單" />
    </a-spin>
    <QuotePreviewDrawer :open="!!previewQuoteId" :quote-id="previewQuoteId" @close="previewQuoteId = null" />
    <ShipmentPreviewModal :open="!!previewShipmentId" :shipment-id="previewShipmentId" @close="previewShipmentId = null" />
  </a-drawer>
</template>

<style scoped>
.head {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 12px;
  flex-wrap: wrap;
}
.no {
  font-size: 18px;
  font-weight: 600;
}
.muted {
  color: #8c8c8c;
}
.gap {
  margin-top: 16px;
}
.section {
  margin: 20px 0 8px;
  font-weight: 600;
}
.pre {
  white-space: pre-wrap;
}
.term-shipments {
  display: flex;
  flex-direction: column;
  gap: 4px;
}
.term-shipment {
  display: grid;
  grid-template-columns: 160px 110px 80px 1fr;
  align-items: center;
  font-size: 13px;
}
.term-shipment .amt {
  text-align: right;
  font-variant-numeric: tabular-nums;
}
.done {
  color: #8c8c8c;
}
.totals {
  margin: 12px 0 0 auto;
  width: 260px;
  font-variant-numeric: tabular-nums;
}
.totals div {
  display: flex;
  justify-content: space-between;
  padding: 2px 0;
}
.totals .total {
  font-weight: 600;
  font-size: 15px;
  border-top: 1px solid #f0f0f0;
  margin-top: 4px;
  padding-top: 6px;
}
</style>
