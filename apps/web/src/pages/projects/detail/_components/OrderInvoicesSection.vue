<script setup lang="ts">
/**
 * @component OrderInvoicesSection
 * 選中訂單的「發票紀錄」區塊（亦可切換檢視未綁定訂單的歷史舊發票，或在無訂單讀取權時降級顯示全專案發票）：
 * - 依對應訂單向後端分頁查詢發票，顯示未稅／含稅金額、1 對多附件浮層與編輯／作廢／刪除操作。
 * - 發票不再維護收款狀態（入帳以有效出貨單為準，發票僅供與出貨金額核對是否漏開發票）。
 */
import { computed, reactive, ref, watch } from 'vue';
import { message, Modal, theme } from 'ant-design-vue';
import { DeleteOutlined, EditOutlined, FileTextOutlined, PlusOutlined, StopOutlined } from '@ant-design/icons-vue';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/vue-query';
import DataTable, { type TableChange } from '@/app/components/DataTable.vue';
import AttachmentCellPopover from '@/app/components/AttachmentCellPopover.vue';
import InvoiceFormModal from './InvoiceFormModal.vue';
import { dataColumns } from '@/shared/table/data-table';
import type { ProjectDetail } from '@/shared/services/business-service';
import {
  deleteInvoiceApi,
  listInvoicesApi,
  voidInvoiceApi,
  type Invoice,
  type Order,
} from '@/shared/services/document-service';
import { formatMoney } from '@/shared/types/business';

const props = withDefaults(
  defineProps<{
    project: ProjectDetail;
    order: Order | null;
    /** 檢視未綁定訂單的歷史發票 */
    unlinkedMode?: boolean;
    /** 自訂角色僅有 invoices:read 無 orders:read 時，顯示全專案發票 */
    allProjectMode?: boolean;
  }>(),
  { unlinkedMode: false, allProjectMode: false },
);
const emit = defineEmits<{ changed: [] }>();

const queryClient = useQueryClient();
const paging = reactive({ page: 1, pageSize: 10 });

watch(
  () => [props.order?.id, props.unlinkedMode, props.allProjectMode],
  () => {
    paging.page = 1;
  },
);

const invoices = useQuery({
  queryKey: computed(() => [
    'invoices',
    props.project.id,
    props.allProjectMode ? 'all' : props.unlinkedMode ? 'unlinked' : (props.order?.id ?? 'none'),
    paging.page,
    paging.pageSize,
  ]),
  queryFn: () =>
    listInvoicesApi(props.project.id, {
      orderId: !props.allProjectMode && !props.unlinkedMode ? props.order?.id : undefined,
      unlinkedOnly: props.unlinkedMode || undefined,
      page: paging.page,
      pageSize: paging.pageSize,
    }),
  enabled: computed(() => props.allProjectMode || props.unlinkedMode || !!props.order?.id),
  placeholderData: keepPreviousData,
});

function onTableChange(change: TableChange) {
  Object.assign(paging, { page: change.page, pageSize: change.pageSize });
}

const typeLabels: Record<Invoice['invoiceType'], string> = {
  duplicate: '二聯式',
  triplicate: '三聯式',
  e_invoice: '電子發票',
};

// 開票應等於已出貨：超過的部分是預開或多開（由後端逐訂單計算，與請款頁籤上方的多開金額同一口徑）。
const overBilledAmount = computed(() => (props.order && props.order.status !== 'cancelled' ? (props.order.overInvoicedAmount ?? 0) : 0));

const modalOpen = ref(false);
const editingInvoice = ref<Invoice | null>(null);

function openCreate() {
  editingInvoice.value = null;
  modalOpen.value = true;
}

function openEdit(row: Invoice) {
  editingInvoice.value = row;
  modalOpen.value = true;
}

async function refreshAll() {
  await Promise.all([
    queryClient.invalidateQueries({ queryKey: ['invoices', props.project.id] }),
    queryClient.invalidateQueries({ queryKey: ['orders', props.project.id] }),
    queryClient.invalidateQueries({ queryKey: ['order'] }),
  ]);
  emit('changed');
}

const voiding = reactive<{ invoice: Invoice | null; reason: string }>({ invoice: null, reason: '' });
const voidSaving = ref(false);

async function saveVoid() {
  if (!voiding.invoice) return;
  if (!voiding.reason.trim()) {
    message.warning('請填寫作廢原因');
    return;
  }
  voidSaving.value = true;
  try {
    await voidInvoiceApi(voiding.invoice.id, voiding.reason);
    message.success('發票已作廢');
    voiding.invoice = null;
    await refreshAll();
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    voidSaving.value = false;
  }
}

function remove(row: Invoice) {
  Modal.confirm({
    title: `刪除發票 ${row.invoiceNo}？`,
    content: '只適用於輸入錯誤；刪除後號碼可重新登錄。已開出給客戶的發票請改用「作廢」。',
    okType: 'danger',
    okText: '刪除',
    cancelText: '取消',
    onOk: async () => {
      try {
        await deleteInvoiceApi(row.id);
        message.success('發票已刪除');
        await refreshAll();
      } catch (error) {
        message.error((error as Error).message);
      }
    },
  });
}

const col = dataColumns<Invoice>();
const columns = computed(() => [
  col.accessor('invoiceNo', { header: '發票號碼', meta: { width: 180 } }),
  col.accessor('invoiceDate', { header: '發票日期', meta: { width: 115 } }),
  col.accessor('invoiceType', { header: '類型', meta: { width: 90 } }),
  ...(props.allProjectMode ? [col.accessor('orderNo', { header: '對應訂單', meta: { width: 130 } })] : []),
  col.accessor('salesAmount', { header: '未稅金額', meta: { width: 120, align: 'right' } }),
  col.accessor('totalAmount', { header: '含稅金額', meta: { width: 120, align: 'right' } }),
  col.display({ id: 'attachments', header: '附件', meta: { width: 185, align: 'center' } }),
  col.display({ id: 'ops', header: '操作', meta: { width: 110, align: 'center' } }),
]);

const sectionTitle = computed(() => {
  if (props.allProjectMode) return '專案發票紀錄';
  if (props.unlinkedMode) return '未綁定訂單的舊發票紀錄';
  return `發票紀錄（對應訂單 ${props.order?.orderNo ?? ''}）`;
});

const canOpenCreate = computed(
  () => !!invoices.data.value?.canCreate && !props.unlinkedMode && props.order?.status !== 'cancelled',
);

const { token } = theme.useToken();
const vars = computed(() => ({
  '--is-border': token.value.colorBorderSecondary,
  '--is-bg': token.value.colorBgContainer,
  '--is-blue': '#0958d9',
  '--is-blue-bg': '#e6f4ff',
  '--is-blue-border': '#91caff',
  '--is-muted': token.value.colorTextSecondary,
}));
</script>

<template>
  <section class="sec-card" :style="vars">
    <header class="sec-head">
      <div class="sec-title-group">
        <span class="sec-icon"><FileTextOutlined /></span>
        <h4>{{ sectionTitle }}</h4>
        <!-- 金額只算有效發票，所以張數也拆開寫：有效幾張、作廢幾張。 -->
        <span class="count-pill">{{ invoices.data.value?.activeCount ?? 0 }} 張有效</span>
        <span v-if="(invoices.data.value?.voidedCount ?? 0) > 0" class="count-pill void">{{ invoices.data.value?.voidedCount }} 張作廢</span>
        <span class="summary-text">
          有效開立 {{ formatMoney(invoices.data.value?.totalAmount) }}
        </span>
        <a-tag v-if="overBilledAmount > 0" color="red" class="tag-tight app-display-tag">
          多開 {{ formatMoney(overBilledAmount) }}
        </a-tag>
        <a-tag v-if="order?.status === 'cancelled' && (invoices.data.value?.totalAmount ?? 0) > 0" color="orange" class="tag-tight app-display-tag">
          訂單已取消，尚有有效發票
        </a-tag>
      </div>
      <div>
        <a-tag class="app-display-tag" v-if="order?.status === 'cancelled'" color="default">訂單已取消，無法新增發票</a-tag>
        <a-button v-else-if="canOpenCreate" type="primary" size="small" @click="openCreate">
          <PlusOutlined /> 新增發票
        </a-button>
      </div>
    </header>

    <DataTable
      :data="invoices.data.value?.items ?? []"
      :columns="columns"
      row-key="id"
      size="small"
      :loading="invoices.isFetching.value"
      :pagination="
        (invoices.data.value?.total ?? 0) > paging.pageSize
          ? { page: paging.page, pageSize: paging.pageSize, total: invoices.data.value?.total ?? 0, showSizeChanger: false, showTotal: (t: number) => `共 ${t} 張` }
          : false
      "
      :scroll-x="800"
      @change="onTableChange"
    >
      <template #cell="{ columnId, record }">
        <template v-if="columnId === 'invoiceNo'">
          <span class="mono" :class="{ voided: record.status === 'void' }">{{ record.invoiceNo }}</span>
          <a-tag v-if="record.status === 'void'" color="red" class="ml-4 app-display-tag">作廢</a-tag>
          <div v-if="record.buyerName" class="sub-meta">{{ record.buyerName }}</div>
          <div v-if="record.status === 'void'" class="sub-meta">作廢原因：{{ record.voidReason || '—' }}</div>
        </template>
        <template v-else-if="columnId === 'invoiceType'">
          {{ typeLabels[record.invoiceType] }}
        </template>
        <template v-else-if="columnId === 'salesAmount'">
          <span class="num" :class="{ voided: record.status === 'void' }">{{ formatMoney(record.salesAmount) }}</span>
        </template>
        <template v-else-if="columnId === 'totalAmount'">
          <strong class="num" :class="{ voided: record.status === 'void' }">{{ formatMoney(record.totalAmount) }}</strong>
        </template>
        <template v-else-if="columnId === 'attachments'">
          <AttachmentCellPopover
            owner-type="invoice"
            :owner-id="record.id"
            :attachments="record.attachments"
            :can-upload="!!invoices.data.value?.canUpdate && record.status === 'issued'"
            :can-download="!!invoices.data.value?.canDownloadAttachment"
            category="發票"
            @changed="refreshAll"
          />
        </template>
        <template v-else-if="columnId === 'ops'">
          <div v-if="record.status === 'issued'" class="ops">
            <a-tooltip v-if="invoices.data.value?.canUpdate" title="編輯發票">
              <a-button type="text" size="small" aria-label="編輯發票" @click="openEdit(record)"><EditOutlined /></a-button>
            </a-tooltip>
            <a-tooltip v-if="invoices.data.value?.canVoid" title="作廢發票">
              <a-button
                type="text"
                size="small"
                danger
                aria-label="作廢發票"
                @click="Object.assign(voiding, { invoice: record, reason: '' })"
              >
                <StopOutlined />
              </a-button>
            </a-tooltip>
            <a-tooltip v-if="invoices.data.value?.canDelete" title="刪除發票（僅限輸入錯誤重登）">
              <a-button type="text" size="small" danger aria-label="刪除發票" @click="remove(record)"><DeleteOutlined /></a-button>
            </a-tooltip>
          </div>
        </template>
      </template>
      <template #empty>
        <div class="empty-msg">尚未新增發票</div>
      </template>
    </DataTable>

    <InvoiceFormModal
      :open="modalOpen"
      :project="project"
      :default-order="order"
      :invoice="editingInvoice"
      @close="modalOpen = false"
      @saved="emit('changed')"
      @changed="refreshAll"
    />

    <a-modal
      :open="!!voiding.invoice"
      :title="`作廢發票：${voiding.invoice?.invoiceNo ?? ''}`"
      :confirm-loading="voidSaving"
      ok-text="確認作廢"
      cancel-text="取消"
      :ok-button-props="{ danger: true }"
      @ok="saveVoid"
      @cancel="voiding.invoice = null"
    >
      <a-textarea v-model:value="voiding.reason" :rows="3" placeholder="請填寫作廢原因（必填）" />
    </a-modal>
  </section>
</template>

<style scoped>
.sec-card {
  border: 1px solid var(--is-border);
  border-radius: 10px;
  background: var(--is-bg);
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
  background: var(--is-blue-bg);
  color: var(--is-blue);
  border: 1px solid var(--is-blue-border);
}
h4 {
  margin: 0;
  font-size: 15px;
  font-weight: 600;
}
.count-pill {
  padding: 1px 8px;
  border-radius: 999px;
  background: var(--is-blue-bg);
  color: var(--is-blue);
  border: 1px solid var(--is-blue-border);
  font-size: 12px;
  font-weight: 500;
}
.count-pill.void {
  background: #fff1f0;
  color: #cf1322;
  border-color: #ffccc7;
}
.summary-text {
  color: var(--is-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
.tag-tight {
  margin: 0;
}
.ml-4 {
  margin-left: 4px;
}
.mono {
  font-variant-numeric: tabular-nums;
  font-weight: 500;
}
.voided {
  text-decoration: line-through;
  color: var(--is-muted);
}
.sub-meta {
  color: var(--is-muted);
  font-size: 11px;
  margin-top: 2px;
}
.small {
  font-size: 12px;
}
.num {
  font-variant-numeric: tabular-nums;
}
.ops {
  display: inline-flex;
  align-items: center;
  justify-content: flex-end;
  gap: 2px;
}
.empty-msg {
  padding: 14px 0;
  color: var(--is-muted);
  font-size: 13px;
}
</style>
