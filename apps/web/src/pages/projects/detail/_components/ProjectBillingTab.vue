<script setup lang="ts">
/**
 * @component ProjectBillingTab
 * 專案明細「出貨／發票請款」整合頁籤：
 * 1. 頂部專案總覽：4 張請款指標卡（訂單總金額、已出貨金額、已開票金額、待補開發票）與出貨／開票雙進度條（統一以訂單總額為分母，相容訂金先行開票與 0 出貨情境）。
 * 2. 訂單請款一覽（Master）：預設選中第一張有效訂單，點擊任一訂單列呈現 Active 左側主題邊條與底色高亮。
 * 3. 選中訂單工作區（Detail）：
 *    - 上層左 1/3「訂單付款條件」（唯讀・來自訂單，點擊期別可過濾右側出貨單）＋ 上層右 2/3「付款條件對應出貨單」。
 *    - 下層全寬「發票紀錄（對應選中訂單）」。
 * 4. 相容未綁定訂單的歷史舊發票，以及僅有單一資源讀取權的自訂角色。
 */
import { computed, reactive, ref, watch } from 'vue';
import { theme } from 'ant-design-vue';
import {
  CarOutlined,
  ClockCircleOutlined,
  ContainerOutlined,
  FileDoneOutlined,
  FileTextOutlined,
} from '@ant-design/icons-vue';
import { keepPreviousData, useQuery } from '@tanstack/vue-query';
import DataTable, { type TableChange } from '@/app/components/DataTable.vue';
import OrderPreviewDrawer from '@/app/components/OrderPreviewDrawer.vue';
import OrderShipmentsSection from './OrderShipmentsSection.vue';
import OrderInvoicesSection from './OrderInvoicesSection.vue';
import { useMe } from '@/app/composables/use-me';
import { dataColumns } from '@/shared/table/data-table';
import type { ProjectDetail } from '@/shared/services/business-service';
import {
  getOrderApi,
  listOrdersApi,
  type Order,
  type OrderPaymentTerm,
  type OrderStatus,
} from '@/shared/services/document-service';
import { formatMoney } from '@/shared/types/business';

const props = defineProps<{ project: ProjectDetail }>();
const emit = defineEmits<{ changed: [] }>();

const { can } = useMe();
const canReadOrders = computed(() => can('orders', 'read'));
const canReadInvoices = computed(() => can('invoices', 'read'));

const orderPaging = reactive({ page: 1, pageSize: 10 });
const ordersQuery = useQuery({
  queryKey: computed(() => ['orders', props.project.id, 'billing', orderPaging.page, orderPaging.pageSize]),
  queryFn: () => listOrdersApi(props.project.id, { page: orderPaging.page, pageSize: orderPaging.pageSize }),
  enabled: canReadOrders,
  placeholderData: keepPreviousData,
});

function onOrdersTableChange(change: TableChange) {
  Object.assign(orderPaging, { page: change.page, pageSize: change.pageSize });
}

const selectedOrderId = ref<string | null>(null);
const selectedTermId = ref<string | null>(null);
const viewingUnlinked = ref(false);
const previewOrderId = ref<string | null>(null);

watch(
  () => ordersQuery.data.value?.items,
  (items) => {
    if (!items?.length) {
      selectedOrderId.value = null;
      selectedTermId.value = null;
      return;
    }
    if (viewingUnlinked.value) return;
    if (!selectedOrderId.value || !items.some((item) => item.id === selectedOrderId.value)) {
      const preferred = items.find((item) => item.status !== 'cancelled') ?? items[0];
      selectedOrderId.value = preferred.id;
      selectedTermId.value = null;
    }
  },
  { immediate: true },
);

const selectedOrder = computed(() =>
  viewingUnlinked.value ? null : (ordersQuery.data.value?.items.find((item) => item.id === selectedOrderId.value) ?? null),
);

function selectOrder(row: Order) {
  viewingUnlinked.value = false;
  if (selectedOrderId.value !== row.id) {
    selectedOrderId.value = row.id;
    selectedTermId.value = null;
  }
}

function switchToUnlinked() {
  viewingUnlinked.value = true;
  selectedTermId.value = null;
}

const orderDetail = useQuery({
  queryKey: computed(() => ['order', selectedOrder.value?.id]),
  queryFn: () => getOrderApi(selectedOrder.value!.id),
  enabled: computed(() => !!selectedOrder.value?.id),
});

const paymentSchedule = computed(() => orderDetail.data.value?.paymentSchedule ?? []);
const selectedTermObj = computed(() => paymentSchedule.value.find((term) => term.id === selectedTermId.value) ?? null);
const totalRemaining = computed(() => paymentSchedule.value.reduce((sum, term) => sum + Math.max(term.remaining, 0), 0));

function toggleTermFilter(term: OrderPaymentTerm) {
  selectedTermId.value = selectedTermId.value === term.id ? null : term.id;
}

function termState(term: OrderPaymentTerm): { text: string; color: string } {
  if (term.allocated <= 0) return { text: '未出貨', color: 'default' };
  if (term.remaining > 0) return { text: `餘 ${formatMoney(term.remaining)}`, color: 'blue' };
  const activeLines = term.shipments.filter((line) => line.counted);
  const allDelivered = activeLines.length > 0 && activeLines.every((line) => line.status === 'delivered');
  return allDelivered ? { text: '已簽收完畢', color: 'green' } : { text: '已出齊', color: 'cyan' };
}

const summary = computed(() => ordersQuery.data.value?.billingSummary);
const orderTotal = computed(() => summary.value?.orderTotal ?? 0);
const shippedTotal = computed(() => summary.value?.shippedTotal ?? 0);
const invoicedTotal = computed(() => summary.value?.invoicedTotal ?? 0);
const shippedNet = computed(() => summary.value?.shippedNet ?? 0);
const invoicedNet = computed(() => summary.value?.invoicedNet ?? 0);
const pendingInvoiceTotal = computed(() => summary.value?.pendingInvoiceTotal ?? 0);
const overInvoicedTotal = computed(() => summary.value?.overInvoicedTotal ?? 0);

const shipPercent = computed(() =>
  orderTotal.value > 0 ? Math.min(Math.round((shippedTotal.value / orderTotal.value) * 100), 100) : 0,
);
// 開票應等於已出貨（不是訂單總額）：已開票 ÷ 已出貨。超過 100% 代表多開，百分比照實顯示，進度條滿格改用警示色。
const invoiceRatio = computed(() => {
  if (shippedTotal.value > 0) return Math.round((invoicedTotal.value / shippedTotal.value) * 100);
  return invoicedTotal.value > 0 ? 100 : 0;
});
const invoicePercent = computed(() => Math.min(invoiceRatio.value, 100));

const orderStatusLabels: Record<OrderStatus, [string, string]> = {
  received: ['已接單', 'blue'],
  delivered: ['已出貨', 'green'],
  cancelled: ['已取消', 'default'],
};

const orderCol = dataColumns<Order>();
const orderColumns = computed(() => [
  orderCol.accessor('orderNo', { header: '訂單編號', meta: { width: 210 } }),
  orderCol.accessor('orderDate', { header: '訂單日期', meta: { width: 110 } }),
  orderCol.accessor('status', { header: '訂單狀態', meta: { width: 120 } }),
  orderCol.accessor('total', { header: '訂單總金額', meta: { width: 135, align: 'right' } }),
  orderCol.accessor('shippedTotal', { header: '已出貨金額', meta: { width: 135, align: 'right' } }),
  ...(canReadInvoices.value
    ? [
        orderCol.accessor('invoicedAmount', { header: '已開票金額', meta: { width: 145, align: 'right' } }),
        orderCol.accessor('pendingInvoiceAmount', { header: '待補開發票', meta: { width: 135, align: 'right' } }),
      ]
    : []),
]);

const termCol = dataColumns<OrderPaymentTerm>();
const termColumns = [
  termCol.accessor('number', { header: '期別', meta: { width: 52, align: 'center' } }),
  termCol.accessor('description', { header: '付款條件' }),
  termCol.accessor('amount', { header: '約定金額', meta: { width: 105, align: 'right' } }),
  termCol.display({ id: 'state', header: '出貨進度', meta: { width: 105, align: 'right' } }),
];

async function onChildChanged() {
  await Promise.all([ordersQuery.refetch(), orderDetail.refetch()]);
  emit('changed');
}

const { token } = theme.useToken();
const vars = computed(() => ({
  '--bt-border': token.value.colorBorderSecondary,
  '--bt-bg': token.value.colorBgContainer,
  '--bt-fill': token.value.colorFillQuaternary,
  '--bt-primary': token.value.colorPrimary,
  '--bt-primary-bg': `color-mix(in srgb, ${token.value.colorPrimary} 7%, ${token.value.colorBgContainer})`,
  '--bt-primary-border': `color-mix(in srgb, ${token.value.colorPrimary} 28%, ${token.value.colorBgContainer})`,
  '--bt-muted': token.value.colorTextSecondary,
  '--bt-radius': `${token.value.borderRadiusLG}px`,
}));
</script>

<template>
  <div class="bt-root" :style="vars">
    <!-- 特例自訂角色：僅有發票讀取權、無訂單讀取權時，直接顯示專案發票列表 -->
    <OrderInvoicesSection
      v-if="!canReadOrders && canReadInvoices"
      :project="project"
      :order="null"
      all-project-mode
      @changed="emit('changed')"
    />

    <template v-else-if="canReadOrders">
      <!-- 1. 頂部專案請款 KPI 卡片 -->
      <div class="kpi-grid" :class="{ 'two-cols': !canReadInvoices }">
        <div class="kpi-card neutral">
          <span class="kpi-icon"><ContainerOutlined /></span>
          <div class="kpi-body">
            <div class="kpi-label">訂單總金額</div>
            <div class="kpi-val">NT$ {{ formatMoney(orderTotal) }}</div>
            <div class="kpi-sub">未稅 NT$ {{ formatMoney(summary?.orderAmount ?? 0) }}</div>
          </div>
        </div>

        <div class="kpi-card green">
          <span class="kpi-icon"><CarOutlined /></span>
          <div class="kpi-body">
            <div class="kpi-label">已出貨金額</div>
            <div class="kpi-val">NT$ {{ formatMoney(shippedTotal) }}</div>
            <div class="kpi-sub">未稅 NT$ {{ formatMoney(shippedNet) }}</div>
            <div class="kpi-sub">依未取消出貨單認列入帳（含稅）</div>
          </div>
        </div>

        <div v-if="canReadInvoices" class="kpi-card blue">
          <span class="kpi-icon"><FileDoneOutlined /></span>
          <div class="kpi-body">
            <div class="kpi-label">已開票金額</div>
            <div class="kpi-val">NT$ {{ formatMoney(invoicedTotal) }}</div>
            <div class="kpi-sub">未稅 NT$ {{ formatMoney(invoicedNet) }}</div>
            <div class="kpi-sub">對應已出貨金額核對開票</div>
          </div>
        </div>

        <div v-if="canReadInvoices" class="kpi-card amber">
          <span class="kpi-icon"><ClockCircleOutlined /></span>
          <div class="kpi-body">
            <div class="kpi-label">待補開發票</div>
            <div class="kpi-val">NT$ {{ formatMoney(pendingInvoiceTotal) }}</div>
            <div class="kpi-sub">
              <template v-if="pendingInvoiceTotal > 0">已出貨尚未開立發票差額</template>
              <template v-else-if="overInvoicedTotal === 0">已出貨金額皆已開票</template>
              <template v-else>沒有待補開</template>
            </div>
            <div v-if="overInvoicedTotal > 0" class="kpi-sub over">多開發票 NT$ {{ formatMoney(overInvoicedTotal) }}（開票超過出貨）</div>
          </div>
        </div>
      </div>

      <!-- 2. 出貨進度與開票進度雙進度條 -->
      <div class="progress-grid" :class="{ single: !canReadInvoices }">
        <div class="prog-card">
          <div class="prog-head">
            <span class="prog-title"><CarOutlined class="green-text" /> 出貨進度</span>
            <strong class="prog-pct green-text">{{ shipPercent }}%</strong>
          </div>
          <div class="prog-track">
            <div class="prog-bar green-bar" :style="{ width: `${shipPercent}%` }" />
          </div>
          <div class="prog-foot">
            已出貨 NT$ {{ formatMoney(shippedTotal) }} / 訂單總額 NT$ {{ formatMoney(orderTotal) }}
          </div>
        </div>

        <div v-if="canReadInvoices" class="prog-card">
          <div class="prog-head">
            <span class="prog-title"><FileDoneOutlined class="blue-text" /> 開票進度</span>
            <strong class="prog-pct" :class="overInvoicedTotal > 0 ? 'over-text' : 'blue-text'">{{ invoiceRatio }}%</strong>
          </div>
          <div class="prog-track">
            <div class="prog-bar" :class="overInvoicedTotal > 0 ? 'over-bar' : 'blue-bar'" :style="{ width: `${invoicePercent}%` }" />
          </div>
          <div class="prog-foot">
            <span>已開票 NT$ {{ formatMoney(invoicedTotal) }} / 已出貨 NT$ {{ formatMoney(shippedTotal) }}</span>
            <a-tag v-if="pendingInvoiceTotal > 0" color="orange" class="mini-tag app-display-tag">待補開 {{ formatMoney(pendingInvoiceTotal) }}</a-tag>
            <a-tag v-if="overInvoicedTotal > 0" color="red" class="mini-tag app-display-tag">多開 {{ formatMoney(overInvoicedTotal) }}</a-tag>
          </div>
        </div>
      </div>

      <!-- 3. 訂單請款一覽（點擊列選中訂單） -->
      <div class="orders-panel">
        <div class="panel-head">
          <div class="panel-title">
            <FileTextOutlined class="primary-text" />
            <h3>訂單請款一覽</h3>
            <span class="click-hint">點擊訂單列切換下方付款條件、出貨單與發票明細</span>
          </div>
          <span class="rev-note">營收依出貨日期認列</span>
        </div>

        <DataTable
          :data="ordersQuery.data.value?.items ?? []"
          :columns="orderColumns"
          row-key="id"
          size="small"
          :loading="ordersQuery.isFetching.value"
          :active-key="viewingUnlinked ? null : selectedOrderId"
          row-clickable
          :pagination="
            (ordersQuery.data.value?.total ?? 0) > orderPaging.pageSize
              ? { page: orderPaging.page, pageSize: orderPaging.pageSize, total: ordersQuery.data.value?.total ?? 0, showSizeChanger: false, showTotal: (t: number) => `共 ${t} 張訂單` }
              : false
          "
          :scroll-x="860"
          @change="onOrdersTableChange"
          @row-click="selectOrder"
        >
          <template #cell="{ columnId, record }">
            <template v-if="columnId === 'orderNo'">
              <div class="order-no-cell">
                <a-tooltip title="開啟訂單完整內容與品項明細">
                  <button type="button" class="order-no-text" :class="{ cancelled: record.status === 'cancelled' }" @click.stop="previewOrderId = record.id">{{ record.orderNo }}</button>
                </a-tooltip>
                <span v-if="!viewingUnlinked && selectedOrderId === record.id" class="active-badge">檢視中</span>
              </div>
              <div v-if="record.customerPoNo" class="sub-meta">自訂單號：{{ record.customerPoNo }}</div>
            </template>

            <template v-else-if="columnId === 'status'">
              <a-tag class="app-display-tag" :color="orderStatusLabels[record.status][1]">{{ orderStatusLabels[record.status][0] }}</a-tag>
              <div v-if="record.status === 'cancelled' && (record.activeInvoiceCount ?? 0) > 0" class="warn-sub">
                尚有 {{ record.activeInvoiceCount }} 張有效發票
              </div>
            </template>

            <template v-else-if="columnId === 'total'">
              <span class="num" :class="{ cancelled: record.status === 'cancelled' }">
                NT$ {{ formatMoney(record.total) }}
              </span>
              <div v-if="record.status === 'cancelled'" class="sub-meta">不計入總額</div>
            </template>

            <template v-else-if="columnId === 'shippedTotal'">
              <span class="num" :class="{ 'green-text strong': record.shippedTotal > 0 }">
                NT$ {{ formatMoney(record.shippedTotal) }}
              </span>
              <div class="sub-meta">未稅 {{ formatMoney(record.shippedNet) }}</div>
            </template>

            <template v-else-if="columnId === 'invoicedAmount'">
              <span class="num" :class="{ 'blue-text strong': (record.invoicedAmount ?? 0) > 0 }">
                NT$ {{ formatMoney(record.invoicedAmount ?? 0) }}
              </span>
              <div class="sub-meta">未稅 {{ formatMoney(record.invoicedNet ?? 0) }}</div>
              <div v-if="(record.overInvoicedAmount ?? 0) > 0" class="err-sub">多開 {{ formatMoney(record.overInvoicedAmount ?? 0) }}</div>
            </template>

            <template v-else-if="columnId === 'pendingInvoiceAmount'">
              <span class="num" :class="{ 'amber-text strong': (record.pendingInvoiceAmount ?? 0) > 0 }">
                NT$ {{ formatMoney(record.pendingInvoiceAmount ?? 0) }}
              </span>
            </template>
          </template>
          <template #empty>
            <a-empty description="此專案尚無訂單；請先將報價單標記為客戶接受後，於「訂單」分頁產生訂單" />
          </template>
        </DataTable>

        <!-- 若專案有舊版未綁定訂單的發票，提供切換檢視入口 -->
        <div v-if="canReadInvoices && (summary?.unlinkedInvoiceCount ?? 0) > 0" class="unlinked-bar">
          <span>此專案另有 {{ summary?.unlinkedInvoiceCount }} 張舊版未綁定訂單的發票：</span>
          <a v-if="!viewingUnlinked" @click="switchToUnlinked">點此檢視未綁定訂單的發票</a>
          <a v-else-if="ordersQuery.data.value?.items.length" @click="selectOrder(ordersQuery.data.value.items[0])">
            返回檢視訂單明細
          </a>
        </div>
      </div>

      <!-- 4A. 未綁定訂單的舊發票檢視區 -->
      <OrderInvoicesSection
        v-if="viewingUnlinked && canReadInvoices"
        :project="project"
        :order="null"
        unlinked-mode
        @changed="onChildChanged"
      />

      <!-- 4B. 選中訂單的專屬履約與請款工作區 -->
      <div v-else-if="selectedOrder" class="workspace">
        <div class="ws-head">
          <div class="ws-title">
            <span class="ws-pill">目前選中訂單</span>
            <strong>{{ selectedOrder.orderNo }}</strong>
            <a-tag class="app-display-tag" :color="orderStatusLabels[selectedOrder.status][1]">{{ orderStatusLabels[selectedOrder.status][0] }}</a-tag>
            <span class="ws-meta">訂單日期 {{ selectedOrder.orderDate }}</span>
            <span v-if="selectedOrder.customerPoNo" class="ws-meta">· 自訂單號：{{ selectedOrder.customerPoNo }}</span>
            <span class="ws-meta">· 含稅總額 NT$ {{ formatMoney(selectedOrder.total) }}</span>
          </div>
          <a-button size="small" @click="previewOrderId = selectedOrder.id">查看完整訂單內容</a-button>
        </div>

        <a-alert
          v-if="selectedOrder.status === 'cancelled' && (selectedOrder.activeInvoiceCount ?? 0) > 0"
          type="warning"
          show-icon
          message="此訂單已取消，但底下尚有未作廢的有效發票，請於下方發票紀錄確認是否作廢。"
          class="ws-alert"
        />
        <a-alert
          v-else-if="(selectedOrder.overInvoicedAmount ?? 0) > 0"
          type="error"
          show-icon
          class="ws-alert"
          :message="`此訂單已開票比已出貨多 NT$ ${formatMoney(selectedOrder.overInvoicedAmount ?? 0)}`"
          description="開票應等於出貨金額。若是預開發票，後續出貨會自動沖抵；若是重複或金額開錯，請在下方發票紀錄作廢後重開。"
        />

        <!-- 上層：左 1/3 訂單付款條件 ➔ 右 2/3 付款條件對應出貨單 -->
        <div class="ws-upper">
          <section class="terms-card">
            <header class="terms-head">
              <div class="terms-title">
                <span class="terms-icon"><FileTextOutlined /></span>
                <h4>訂單付款條件</h4>
              </div>
              <div class="terms-badges">
                <a v-if="selectedTermId" class="reset-link" @click="selectedTermId = null">顯示全部期別</a>
                <span class="readonly-pill">唯讀・來自訂單</span>
              </div>
            </header>
            <div class="terms-subhint">
              <span class="nowrap">金額基準：{{ selectedOrder.taxIncluded ? '含稅' : '未稅' }}</span> · 點擊期別可篩選右側出貨單
            </div>

            <DataTable
              :data="paymentSchedule"
              :columns="termColumns"
              row-key="id"
              size="small"
              :loading="orderDetail.isFetching.value"
              :active-key="selectedTermId"
              row-clickable
              empty-text="無付款條件分期"
              @row-click="toggleTermFilter"
            >
              <template #cell="{ columnId, record }">
                <template v-if="columnId === 'description'">
                  <div class="term-desc-cell">
                    <span>
                      {{ record.description }}
                      <span v-if="record.inputMode === 'percent' && record.percent !== null" class="muted-text">
                        ({{ record.percent }}%)
                      </span>
                    </span>
                    <div v-if="record.deliveryTerms" class="sub-meta pre">{{ record.deliveryTerms }}</div>
                  </div>
                </template>
                <template v-else-if="columnId === 'amount'">
                  <span class="num">{{ formatMoney(record.amount) }}</span>
                </template>
                <template v-else-if="columnId === 'state'">
                  <a-tag :color="termState(record).color" class="mini-tag app-display-tag">{{ termState(record).text }}</a-tag>
                </template>
              </template>
              <template v-if="paymentSchedule.length" #footer>
                <tr>
                  <td colspan="2"><span class="nowrap">合計（{{ selectedOrder.taxIncluded ? '含稅' : '未稅' }}）</span></td>
                  <td style="text-align: right">{{ formatMoney(selectedOrder.paymentBase) }}</td>
                  <td style="text-align: right">
                    <span v-if="totalRemaining > 0" class="muted-text">餘 {{ formatMoney(totalRemaining) }}</span>
                    <span v-else class="green-text">已全數出齊</span>
                  </td>
                </tr>
              </template>
            </DataTable>
          </section>

          <OrderShipmentsSection
            :project-id="project.id"
            :order="selectedOrder"
            :selected-term="selectedTermObj"
            @clear-term="selectedTermId = null"
            @changed="onChildChanged"
          />
        </div>

        <!-- 下層：全寬 發票紀錄（對應選中訂單） -->
        <OrderInvoicesSection
          v-if="canReadInvoices"
          :project="project"
          :order="selectedOrder"
          @changed="onChildChanged"
        />
      </div>
    </template>

    <OrderPreviewDrawer
      :open="!!previewOrderId"
      :order-id="previewOrderId"
      :current-project-id="project.id"
      @close="previewOrderId = null"
      @changed="onChildChanged"
    />
  </div>
</template>

<style scoped>
.bt-root {
  display: flex;
  flex-direction: column;
  gap: 16px;
  container-type: inline-size;
}
.kpi-grid {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 12px;
}
.kpi-grid.two-cols {
  grid-template-columns: repeat(2, minmax(0, 1fr));
}
.kpi-card {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 14px 16px;
  border-radius: 10px;
  border: 1px solid var(--bt-border);
  min-width: 0;
}
.kpi-card.neutral {
  background: #f8fafc;
  border-color: #e2e8f0;
}
.kpi-card.green {
  background: #f3faf5;
  border-color: #ccebd6;
}
.kpi-card.blue {
  background: #f2f7ff;
  border-color: #cce0ff;
}
.kpi-card.amber {
  background: #fff9f0;
  border-color: #ffe2ba;
}
.kpi-icon {
  flex: none;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 38px;
  height: 38px;
  border-radius: 10px;
  font-size: 19px;
}
.neutral .kpi-icon {
  background: #e6eef8;
  color: #1f4e79;
}
.green .kpi-icon {
  background: #dff5e6;
  color: #237804;
}
.blue .kpi-icon {
  background: #dcebff;
  color: #0958d9;
}
.amber .kpi-icon {
  background: #ffedd1;
  color: #ad4e00;
}
.kpi-body {
  min-width: 0;
}
.kpi-label {
  font-size: 12px;
  color: #595959;
}
.kpi-val {
  font-size: 20px;
  font-weight: 700;
  line-height: 1.3;
  font-variant-numeric: tabular-nums;
  color: #1f2937;
}
.green .kpi-val {
  color: #237804;
}
.blue .kpi-val {
  color: #0958d9;
}
.amber .kpi-val {
  color: #ad4e00;
}
.kpi-sub {
  white-space: nowrap;
  margin-top: 2px;
  font-size: 11px;
  color: #737373;
  font-variant-numeric: tabular-nums;
}
.kpi-sub.over {
  color: #cf1322;
  font-weight: 500;
}

.progress-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
}
.progress-grid.single {
  grid-template-columns: minmax(0, 1fr);
}
.prog-card {
  padding: 12px 16px;
  border: 1px solid var(--bt-border);
  border-radius: 10px;
  background: var(--bt-bg);
}
.prog-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  margin-bottom: 8px;
}
.prog-title {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  font-size: 13px;
  font-weight: 600;
}
.prog-pct {
  font-size: 15px;
  font-variant-numeric: tabular-nums;
}
.prog-track {
  height: 8px;
  border-radius: 999px;
  background: #eef1f5;
  overflow: hidden;
}
.prog-bar {
  height: 100%;
  border-radius: 999px;
  transition: width 0.25s ease;
}
.green-bar {
  background: #2e8b57;
}
.blue-bar {
  background: #1d63dc;
}
/* 開票超過出貨（多開）時進度條與百分比改用錯誤色，提醒要追蹤。 */
.over-bar {
  background: #cf1322;
}
.over-text {
  color: #cf1322;
}
.prog-foot {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
  margin-top: 6px;
  font-size: 12px;
  color: var(--bt-muted);
  font-variant-numeric: tabular-nums;
}

.orders-panel {
  border: 1px solid var(--bt-border);
  border-radius: 10px;
  padding: 14px 16px;
  background: var(--bt-bg);
}
.panel-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  margin-bottom: 10px;
}
.panel-title {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}
.panel-title h3 {
  margin: 0;
  font-size: 15px;
  font-weight: 600;
}
.click-hint {
  font-size: 12px;
  color: var(--bt-muted);
}
.rev-note {
  font-size: 12px;
  color: var(--bt-muted);
}
.order-no-cell {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}
/* 訂單編號是按鈕：點擊開啟訂單 Drawer，點列其他位置才是切換下方明細（click.stop 避免兩者同時觸發）。 */
.order-no-text {
  padding: 0;
  border: 0;
  background: none;
  cursor: pointer;
  font: inherit;
  font-weight: 600;
  color: var(--bt-primary);
  font-variant-numeric: tabular-nums;
}
.order-no-text:hover {
  text-decoration: underline;
}
.order-no-text.cancelled {
  color: var(--bt-muted);
  text-decoration: line-through;
}
.active-badge {
  padding: 0 6px;
  border-radius: 999px;
  background: var(--bt-primary);
  color: #fff;
  font-size: 11px;
  font-weight: 500;
  line-height: 18px;
}
.unlinked-bar {
  margin-top: 10px;
  padding: 8px 12px;
  border-radius: 6px;
  background: var(--bt-fill);
  font-size: 12px;
  display: flex;
  gap: 8px;
  align-items: center;
}

.workspace {
  border: 1px solid var(--bt-primary-border);
  border-radius: 12px;
  background: var(--bt-fill);
  padding: 14px 16px 16px;
  display: flex;
  flex-direction: column;
  gap: 14px;
}
.ws-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}
.ws-title {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}
.ws-pill {
  padding: 2px 8px;
  border-radius: 999px;
  background: var(--bt-primary-bg);
  border: 1px solid var(--bt-primary-border);
  color: var(--bt-primary);
  font-size: 12px;
  font-weight: 600;
}
.ws-meta {
  white-space: nowrap;
  font-size: 12px;
  color: var(--bt-muted);
  font-variant-numeric: tabular-nums;
}
.ws-alert {
  margin: 0;
}
.ws-upper {
  display: grid;
  grid-template-columns: minmax(320px, 0.95fr) minmax(0, 1.85fr);
  gap: 14px;
  align-items: start;
}

.terms-card {
  border: 1px solid var(--bt-border);
  border-radius: 10px;
  background: var(--bt-bg);
  padding: 14px 16px;
  min-width: 0;
}
.terms-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}
.terms-title {
  display: inline-flex;
  align-items: center;
  gap: 8px;
}
.terms-icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 26px;
  height: 26px;
  border-radius: 6px;
  background: var(--bt-primary-bg);
  color: var(--bt-primary);
}
.terms-title h4 {
  margin: 0;
  font-size: 15px;
  font-weight: 600;
}
.terms-badges {
  display: inline-flex;
  align-items: center;
  gap: 8px;
}
.reset-link {
  font-size: 12px;
}
.readonly-pill {
  padding: 1px 8px;
  border-radius: 999px;
  background: var(--bt-fill);
  border: 1px solid var(--bt-border);
  color: var(--bt-muted);
  font-size: 11px;
}
/* 稅別基準與金額成組不拆行，空間不夠時整段移到下一行。 */
.nowrap {
  white-space: nowrap;
}
.terms-subhint {
  margin: 6px 0 10px;
  font-size: 12px;
  color: var(--bt-muted);
}
.term-desc-cell {
  min-width: 0;
}

.primary-text {
  color: var(--bt-primary);
}
.green-text {
  color: #237804;
}
.blue-text {
  color: #0958d9;
}
.amber-text {
  color: #ad4e00;
}
.muted-text {
  color: var(--bt-muted);
  font-weight: 400;
}
.strong {
  font-weight: 600;
}
.cancelled {
  color: var(--bt-muted);
  text-decoration: line-through;
}
.num {
  font-variant-numeric: tabular-nums;
}
.sub-meta {
  white-space: nowrap;
  font-size: 11px;
  color: var(--bt-muted);
  margin-top: 2px;
}
.warn-sub {
  font-size: 11px;
  color: #d46b08;
  margin-top: 2px;
}
.err-sub {
  font-size: 11px;
  color: #cf1322;
  margin-top: 2px;
}
.pre {
  white-space: pre-wrap;
}
.mini-tag {
  margin: 0;
}

@container (max-width: 1040px) {
  .kpi-grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
  .ws-upper {
    grid-template-columns: minmax(0, 1fr);
  }
}
@container (max-width: 620px) {
  .kpi-grid,
  .kpi-grid.two-cols,
  .progress-grid {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
