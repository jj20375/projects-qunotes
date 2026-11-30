<script setup lang="ts">
/**
 * @component ProjectShipmentsTab
 * 專案的出貨單（可多筆）；每張出貨單掛在一張訂單下（同一張訂單可分批出貨）。簽收單等附件可在展開列或編輯視窗管理（可一次傳多個檔案），新增時先挑檔案、儲存後才上傳。
 *
 * 出貨金額由對訂單付款條件的分配決定：一張出貨單可分配多期、一期也可分給多張出貨單，
 * 但每期分配合計不可超過該期金額。表單即時顯示各期可分配餘額與超額提示（顯示用，後端為準），並列出每期已開立的出貨單（點單號開內容彈窗）供開單前對照。
 */
import { computed, reactive, ref } from 'vue';
import dayjs, { type Dayjs } from 'dayjs';
import { message, Modal } from 'ant-design-vue';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/vue-query';
import DataTable, { type TableChange } from '@/app/components/DataTable.vue';
import OrderSelect from '@/app/components/OrderSelect.vue';
import type { RemoteOption } from '@/app/components/RemoteSelect.vue';
import { dataColumns } from '@/shared/table/data-table';
import AttachmentList from '@/app/components/AttachmentList.vue';
import ShipmentPreviewModal from '@/app/components/ShipmentPreviewModal.vue';
import type { ProjectDetail } from '@/shared/services/business-service';
import {
  ACCEPTED_FILE_TYPES,
  deleteShipmentApi,
  formatFileSize,
  getOrderApi,
  listOrdersApi,
  listShipmentsApi,
  MAX_FILE_BYTES,
  saveShipmentApi,
  uploadAttachment,
  type Order,
  type Shipment,
} from '@/shared/services/document-service';
import { formatMoney } from '@/shared/types/business';

const props = defineProps<{ project: ProjectDetail }>();
const emit = defineEmits<{ changed: [] }>();
const queryClient = useQueryClient();
// 搜尋與分頁由後端處理：換頁、換每頁筆數都會重新向 API 取資料。
const paging = reactive({ page: 1, pageSize: 20 });
const shipments = useQuery({
  queryKey: ['shipments', props.project.id, paging],
  queryFn: () => listShipmentsApi(props.project.id, { ...paging }),
  placeholderData: keepPreviousData,
});
// 對應訂單：排除已取消的訂單（activeOnly）與關鍵字搜尋都由後端處理。
const fetchOrders = async (keyword: string): Promise<RemoteOption<Order>[]> =>
  (await listOrdersApi(props.project.id, { activeOnly: true, keyword, pageSize: 20 })).items.map((order) => ({ value: order.id, label: order.orderNo, raw: order }));
function onTableChange(change: TableChange) {
  Object.assign(paging, { page: change.page, pageSize: change.pageSize });
}
const statusLabels: Record<Shipment['status'], [string, string]> = {
  shipped: ['已出貨', 'blue'],
  delivered: ['已簽收', 'green'],
  cancelled: ['已取消', 'default'],
};

const formOpen = ref(false);
const form = reactive<Partial<Shipment> & { date?: Dayjs }>({});
const saving = ref(false);
/** 點開「已開立的出貨單」查看內容（彈窗疊在表單上方） */
const previewShipmentId = ref<string | null>(null);
/** 本次分配金額，以訂單付款條件識別碼為鍵 */
const amounts = reactive<Record<string, number | null>>({});
/** 編輯中的出貨單原本的分配（計算可分配餘額時要加回自己） */
const ownAllocations = ref<Record<string, number>>({});
/** 新增出貨單時先挑好的附件；出貨單還沒有識別碼，儲存成功後才依序上傳。 */
const pendingFiles = ref<File[]>([]);

function stageFile(file: File) {
  if (file.size > MAX_FILE_BYTES) message.error(`${file.name} 超過 20 MB，已略過`);
  else pendingFiles.value.push(file);
  return false;
}

function open(row: Shipment | null) {
  Object.keys(form).forEach((key) => delete (form as Record<string, unknown>)[key]);
  Object.keys(amounts).forEach((key) => delete amounts[key]);
  pendingFiles.value = [];
  Object.assign(form, row ? { ...row, date: dayjs(row.shipDate) } : { date: dayjs(), status: 'shipped' });
  const own: Record<string, number> = {};
  // 已取消的出貨單不佔用額度，自己的分配不用加回。
  if (row && row.status !== 'cancelled') row.allocations.forEach((allocation) => (own[allocation.orderPaymentTermId] = allocation.amount));
  row?.allocations.forEach((allocation) => (amounts[allocation.orderPaymentTermId] = allocation.amount));
  ownAllocations.value = own;
  formOpen.value = true;
}

// 選定訂單後載入它的付款條件（含各期已分配與餘額）。
const orderDetail = useQuery({
  queryKey: computed(() => ['order', form.orderId]),
  queryFn: () => getOrderApi(form.orderId!),
  enabled: computed(() => formOpen.value && !!form.orderId),
});
const termRows = computed(() =>
  (orderDetail.data.value?.paymentSchedule ?? []).map((term) => {
    const available = term.remaining + (ownAllocations.value[term.id] ?? 0);
    // 本次輸入另存為 input，避免蓋掉該期金額 amount。
    const input = amounts[term.id] ?? null;
    return { ...term, available, input, over: form.status !== 'cancelled' && (input ?? 0) > available };
  }),
);
const allocationTotal = computed(() => termRows.value.reduce((sum, term) => sum + (term.input ?? 0), 0));

function onOrderChange() {
  Object.keys(amounts).forEach((key) => delete amounts[key]);
  ownAllocations.value = {};
}

/** 把某期剩下的可分配金額全部帶入。 */
function fillRemaining(termId: string, available: number) {
  amounts[termId] = Math.max(available, 0);
}

async function save() {
  saving.value = true;
  try {
    const saved = await saveShipmentApi(props.project.id, {
      id: form.id,
      orderId: form.orderId,
      shipmentNo: form.shipmentNo,
      shipDate: form.date?.format('YYYY-MM-DD'),
      status: form.status,
      receiverName: form.receiverName ?? null,
      deliveryAddress: form.deliveryAddress ?? null,
      trackingNo: form.trackingNo ?? null,
      note: form.note ?? null,
      allocations: termRows.value.filter((term) => (term.input ?? 0) > 0).map((term) => ({ orderPaymentTermId: term.id, amount: term.input! })),
    });
    // 出貨單已建立，附件上傳失敗不回滾：只列出失敗的檔案，之後可在編輯視窗補傳。
    const failed: string[] = [];
    if (!form.id) {
      for (const file of pendingFiles.value) {
        try {
          await uploadAttachment('shipment', saved.id, file, '簽收單', () => {});
        } catch (error) {
          failed.push(`${file.name}（${(error as Error).message}）`);
        }
      }
    }
    if (failed.length) message.warning(`出貨單已儲存，但這些附件上傳失敗，請編輯出貨單補傳：${failed.join('、')}`, 8);
    else message.success('出貨單已儲存');
    pendingFiles.value = [];
    formOpen.value = false;
    await queryClient.invalidateQueries({ queryKey: ['shipments', props.project.id] });
    await queryClient.invalidateQueries({ queryKey: ['order'] });
    await queryClient.invalidateQueries({ queryKey: ['orders', props.project.id] });
    emit('changed');
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    saving.value = false;
  }
}

function remove(row: Shipment) {
  Modal.confirm({
    title: `刪除出貨單 ${row.shipmentNo}？`,
    okType: 'danger',
    onOk: async () => {
      try {
        await deleteShipmentApi(row.id);
        await queryClient.invalidateQueries({ queryKey: ['shipments', props.project.id] });
        await queryClient.invalidateQueries({ queryKey: ['orders', props.project.id] });
        emit('changed');
      } catch (error) {
        message.error((error as Error).message);
      }
    },
  });
}

const col = dataColumns<Shipment>();
const columns = [
  col.accessor('shipmentNo', { header: '出貨單號', meta: { width: 140 } }),
  col.accessor('shipDate', { header: '出貨日期', meta: { width: 110 } }),
  col.accessor('orderNo', { header: '對應訂單', meta: { width: 140 } }),
  col.accessor('amount', { header: '出貨金額', meta: { width: 110, align: 'right' } }),
  col.accessor('allocations', { header: '對應付款條件', meta: { width: 220 } }),
  col.accessor('receiverName', { header: '收貨人' }),
  col.accessor('trackingNo', { header: '物流單號', meta: { width: 140 } }),
  col.accessor('status', { header: '狀態', meta: { width: 90 } }),
  col.accessor('attachmentCount', { header: '附件', meta: { width: 70 } }),
  col.display({ id: 'ops', header: '', meta: { width: 120 } }),
];
</script>

<template>
  <div class="toolbar">
    <a-button v-if="shipments.data.value?.canCreate" type="primary" @click="open(null)">新增出貨單</a-button>
  </div>
  <DataTable
    :data="shipments.data.value?.items ?? []"
    :columns="columns"
    row-key="id"
    size="small"
    :loading="shipments.isFetching.value"
    :pagination="{ page: paging.page, pageSize: paging.pageSize, total: shipments.data.value?.total ?? 0, showSizeChanger: true, showTotal: (t: number) => `共 ${t} 筆` }"
    :scroll-x="1230"
    @change="onTableChange"
  >
    <template #cell="{ columnId, record }">
      <template v-if="columnId === 'amount'">{{ formatMoney(record.amount) }}</template>
      <template v-else-if="columnId === 'allocations'">
        <div v-for="allocation in record.allocations" :key="allocation.orderPaymentTermId" class="alloc">
          {{ allocation.description }}：{{ formatMoney(allocation.amount) }}
        </div>
      </template>
      <template v-else-if="columnId === 'status'">
        <a-tag :color="statusLabels[record.status as Shipment['status']][1]">{{ statusLabels[record.status as Shipment['status']][0] }}</a-tag>
      </template>
      <template v-else-if="columnId === 'ops'">
        <a-button v-if="shipments.data.value?.canUpdate" type="link" size="small" @click="open(record)">編輯</a-button>
        <a-button v-if="shipments.data.value?.canDelete" type="link" size="small" danger @click="remove(record)">刪除</a-button>
      </template>
    </template>
    <template #expanded="{ record }">
      <AttachmentList owner-type="shipment" :owner-id="record.id" category="簽收單" @changed="queryClient.invalidateQueries({ queryKey: ['shipments', project.id] })" />
    </template>
    <template #empty><a-empty description="還沒有出貨單" /></template>
  </DataTable>

  <a-modal v-model:open="formOpen" :title="form.id ? '編輯出貨單' : '新增出貨單'" :confirm-loading="saving" ok-text="儲存" :width="760" @ok="save">
    <a-form layout="vertical">
      <a-row :gutter="12">
        <a-col :span="24">
          <a-form-item label="對應訂單" required>
            <!-- 出貨單建立後不能改對應的訂單（後端也會擋），編輯時只顯示單號。 -->
            <span v-if="form.id">{{ form.orderNo }}</span>
            <OrderSelect
              v-else
              v-model:value="form.orderId"
              :fetch="fetchOrders"
              :initial-label="form.orderNo ?? undefined"
              :current-project-id="project.id"
              @update:value="onOrderChange"
            />
          </a-form-item>
        </a-col>
        <a-col v-if="form.orderId" :span="24">
          <a-form-item label="本次出貨對應的付款條件" required extra="一張出貨單可對應多期；各期分配合計不可超過該期金額。">
            <a-spin :spinning="orderDetail.isFetching.value">
              <div class="terms">
                <div class="term-head">
                  <span>付款條件</span><span>交貨條件</span><span class="num">可分配</span><span class="num">本次金額</span>
                </div>
                <div v-for="term in termRows" :key="term.id" class="term-block">
                  <div class="term-row">
                    <span>
                      {{ term.number }}. {{ term.description }}<span class="muted">（{{ formatMoney(term.amount) }}）</span>
                      <span class="muted count">已開立 {{ term.shipmentCount }} 張</span>
                    </span>
                    <span class="muted pre">{{ term.deliveryTerms || '—' }}</span>
                    <span class="num">
                      {{ formatMoney(term.available) }}
                      <a v-if="term.available > 0" class="fill" @click="fillRemaining(term.id, term.available)">全帶</a>
                    </span>
                    <span class="num">
                      <a-input-number v-model:value="amounts[term.id]" :min="0" style="width: 100%" :status="term.over ? 'error' : undefined" />
                      <div v-if="term.over" class="error">超過可分配餘額</div>
                    </span>
                  </div>
                  <!-- 這一期已開立的出貨單：開新單前先對照有哪些、各分了多少；已取消的列出但不佔額度。 -->
                  <div v-if="term.shipments.length" class="existing">
                    <div v-for="line in term.shipments" :key="line.shipmentId" class="existing-line" :class="{ muted: !line.counted }">
                      <a @click="previewShipmentId = line.shipmentId">{{ line.shipmentNo }}</a>
                      <span>{{ line.shipDate }}</span>
                      <span>
                        <a-tag :color="statusLabels[line.status]?.[1]">{{ statusLabels[line.status]?.[0] ?? line.status }}</a-tag>
                        <a-tag v-if="line.shipmentId === form.id" color="gold">本張</a-tag>
                      </span>
                      <span class="num">{{ formatMoney(line.amount) }}<span v-if="!line.counted">（不佔額度）</span></span>
                    </div>
                  </div>
                </div>
                <div class="term-total">本次出貨金額合計：<strong>{{ formatMoney(allocationTotal) }}</strong></div>
              </div>
            </a-spin>
          </a-form-item>
        </a-col>
        <a-col :span="14"><a-form-item label="出貨單號" required><a-input v-model:value="form.shipmentNo" /></a-form-item></a-col>
        <a-col :span="10"><a-form-item label="出貨日期" required><a-date-picker v-model:value="form.date" style="width: 100%" /></a-form-item></a-col>
        <a-col :span="12"><a-form-item label="收貨人"><a-input v-model:value="form.receiverName" /></a-form-item></a-col>
        <a-col :span="12">
          <a-form-item label="狀態">
            <a-select v-model:value="form.status" :options="Object.entries(statusLabels).map(([value, [label]]) => ({ value, label }))" />
          </a-form-item>
        </a-col>
        <a-col :span="24"><a-form-item label="送貨地址"><a-input v-model:value="form.deliveryAddress" /></a-form-item></a-col>
        <a-col :span="24"><a-form-item label="物流單號"><a-input v-model:value="form.trackingNo" placeholder="貨運或快遞追蹤號碼" /></a-form-item></a-col>
        <a-col :span="24"><a-form-item label="備註"><a-textarea v-model:value="form.note" :rows="2" /></a-form-item></a-col>
        <a-col :span="24">
          <a-form-item
            label="附件（例如簽收單）"
            :extra="form.id ? '附件的上傳與刪除會立即生效，不需要按儲存。' : '可一次選多個檔案；按儲存建立出貨單後才會上傳。'"
          >
            <AttachmentList
              v-if="form.id"
              owner-type="shipment"
              :owner-id="form.id"
              category="簽收單"
              @changed="queryClient.invalidateQueries({ queryKey: ['shipments', project.id] })"
            />
            <template v-else>
              <a-upload :before-upload="stageFile" :show-upload-list="false" :accept="ACCEPTED_FILE_TYPES" multiple>
                <a-button>選擇檔案</a-button>
              </a-upload>
              <div v-for="(file, index) in pendingFiles" :key="`${file.name}-${index}`" class="staged">
                <span>{{ file.name }}</span>
                <span class="muted">{{ formatFileSize(file.size) }}</span>
                <a @click="pendingFiles.splice(index, 1)">移除</a>
              </div>
            </template>
          </a-form-item>
        </a-col>
      </a-row>
    </a-form>
  </a-modal>

  <ShipmentPreviewModal :open="!!previewShipmentId" :shipment-id="previewShipmentId" @close="previewShipmentId = null" />
</template>

<style scoped>
.toolbar {
  display: flex;
  justify-content: flex-end;
  margin-bottom: 12px;
}
.alloc {
  font-size: 12px;
  line-height: 1.6;
}
.terms {
  border: 1px solid #f0f0f0;
  border-radius: 6px;
  padding: 8px 12px;
}
.term-head,
.term-row {
  display: grid;
  grid-template-columns: minmax(0, 1.2fr) minmax(0, 1fr) 120px 150px;
  gap: 8px;
  align-items: start;
}
.term-head {
  color: #8c8c8c;
  font-size: 12px;
  padding-bottom: 6px;
  border-bottom: 1px solid #f0f0f0;
}
.term-block {
  padding: 8px 0;
  border-bottom: 1px dashed #f0f0f0;
}
.count {
  display: inline-block;
  margin-left: 8px;
  font-size: 12px;
  white-space: nowrap;
}
.existing {
  margin-top: 6px;
  padding: 6px 8px;
  background: #fafafa;
  border-radius: 4px;
}
.existing-line {
  display: grid;
  grid-template-columns: minmax(0, 1.2fr) 100px 120px 1fr;
  align-items: center;
  gap: 8px;
  font-size: 12px;
  line-height: 24px;
}
.num {
  text-align: right;
  font-variant-numeric: tabular-nums;
}
.muted {
  color: #8c8c8c;
}
.pre {
  white-space: pre-wrap;
  font-size: 12px;
}
.fill {
  margin-left: 6px;
  font-size: 12px;
}
.error {
  color: #cf1322;
  font-size: 12px;
}
.staged {
  display: flex;
  gap: 12px;
  align-items: center;
  margin-top: 6px;
  font-size: 13px;
}
.term-total {
  padding-top: 8px;
  text-align: right;
}
</style>
