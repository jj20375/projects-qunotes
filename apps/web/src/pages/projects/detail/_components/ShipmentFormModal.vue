<script setup lang="ts">
/**
 * @component ShipmentFormModal
 * 新增／編輯出貨單彈窗：
 * - 自動對應當前選中的訂單（編輯既有出貨單時鎖定原訂單），載入各期付款條件與尚可分配餘額。
 * - 即時試算本次出貨的「未稅金額」與「含稅金額」（僅供畫面對照，儲存時由後端重算與驗證餘額）。
 * - 當所屬訂單為「已取消」時，禁止將出貨單設為有效狀態（僅能維持已取消）。
 * - 底部整合 AttachmentDropzone 支援多檔拖曳與佇列上傳。
 */
import { computed, reactive, ref, watch } from 'vue';
import dayjs, { type Dayjs } from 'dayjs';
import { message, theme } from 'ant-design-vue';
import { useQuery, useQueryClient } from '@tanstack/vue-query';
import AttachmentDropzone from '@/app/components/AttachmentDropzone.vue';
import ShipmentPreviewModal from '@/app/components/ShipmentPreviewModal.vue';
import {
  getOrderApi,
  saveShipmentApi,
  uploadAttachment,
  type Order,
  type Shipment,
} from '@/shared/services/document-service';
import { formatMoney } from '@/shared/types/business';

const props = defineProps<{
  open: boolean;
  projectId: string;
  order: Order | null;
  shipment: Shipment | null;
  /** 左側若正篩選某期付款條件，開啟新增視窗時高亮提示該期 */
  preferredTermId?: string | null;
}>();
const emit = defineEmits<{
  close: [];
  saved: [];
  changed: [];
}>();

const queryClient = useQueryClient();
const saving = ref(false);
const previewShipmentId = ref<string | null>(null);
const pendingFiles = ref<File[]>([]);

const form = reactive<{
  id?: string;
  orderId?: string;
  orderNo?: string | null;
  shipmentNo: string;
  date: Dayjs;
  status: Shipment['status'];
  receiverName: string;
  deliveryAddress: string;
  trackingNo: string;
  note: string;
}>({
  shipmentNo: '',
  date: dayjs(),
  status: 'shipped',
  receiverName: '',
  deliveryAddress: '',
  trackingNo: '',
  note: '',
});

const amounts = reactive<Record<string, number | null>>({});
const ownAllocations = ref<Record<string, number>>({});

const statusLabels: Record<Shipment['status'], [string, string]> = {
  shipped: ['已出貨', 'blue'],
  delivered: ['已簽收', 'green'],
  cancelled: ['已取消', 'default'],
};

watch(
  () => [props.open, props.shipment, props.order] as const,
  ([isOpen]) => {
    if (!isOpen) return;
    Object.keys(amounts).forEach((key) => delete amounts[key]);
    pendingFiles.value = [];
    const row = props.shipment;
    if (row) {
      form.id = row.id;
      form.orderId = row.orderId;
      form.orderNo = row.orderNo;
      form.shipmentNo = row.shipmentNo;
      form.date = dayjs(row.shipDate);
      form.status = row.status;
      form.receiverName = row.receiverName ?? '';
      form.deliveryAddress = row.deliveryAddress ?? '';
      form.trackingNo = row.trackingNo ?? '';
      form.note = row.note ?? '';
      const own: Record<string, number> = {};
      if (row.status !== 'cancelled') {
        row.allocations.forEach((alloc) => {
          own[alloc.orderPaymentTermId] = alloc.amount;
        });
      }
      row.allocations.forEach((alloc) => {
        amounts[alloc.orderPaymentTermId] = alloc.amount;
      });
      ownAllocations.value = own;
    } else {
      form.id = undefined;
      form.orderId = props.order?.id;
      form.orderNo = props.order?.orderNo ?? null;
      form.shipmentNo = '';
      form.date = dayjs();
      form.status = 'shipped';
      form.receiverName = '';
      form.deliveryAddress = '';
      form.trackingNo = '';
      form.note = '';
      ownAllocations.value = {};
    }
  },
  { immediate: true },
);

const orderDetail = useQuery({
  queryKey: computed(() => ['order', form.orderId]),
  queryFn: () => getOrderApi(form.orderId!),
  enabled: computed(() => props.open && !!form.orderId),
});

const isOrderCancelled = computed(() => orderDetail.data.value?.status === 'cancelled' || props.order?.status === 'cancelled');

const statusOptions = computed(() =>
  (Object.entries(statusLabels) as [Shipment['status'], [string, string]][]).map(([value, [label]]) => ({
    value,
    label,
    disabled: isOrderCancelled.value && value !== 'cancelled',
  })),
);

const termRows = computed(() =>
  (orderDetail.data.value?.paymentSchedule ?? []).map((term) => {
    const available = term.remaining + (ownAllocations.value[term.id] ?? 0);
    const input = amounts[term.id] ?? null;
    return {
      ...term,
      available,
      input,
      over: form.status !== 'cancelled' && (input ?? 0) > available,
      preferred: !form.id && props.preferredTermId === term.id,
    };
  }),
);

const allocationTotal = computed(() => termRows.value.reduce((sum, term) => sum + (term.input ?? 0), 0));

// 與後端 OrderRules.ShipmentAmounts 保持相同換算邏輯供畫面即時對照。
const previewAmounts = computed(() => {
  const detail = orderDetail.data.value;
  const alloc = allocationTotal.value;
  if (!detail || alloc === 0) return { net: 0, total: 0 };
  if (detail.taxType !== 'taxable' || detail.taxRate === 0) return { net: alloc, total: alloc };
  const factor = detail.currency === 'TWD' ? 1 : 100;
  const round = (val: number) => Math.round((val + Number.EPSILON) * factor) / factor;
  if (detail.taxIncluded) {
    const net = alloc === detail.total ? detail.amount : round(alloc / (1 + detail.taxRate / 100));
    return { net, total: alloc };
  }
  const total = detail.amount > 0 ? round((alloc * detail.total) / detail.amount) : round(alloc * (1 + detail.taxRate / 100));
  return { net: alloc, total };
});

function fillRemaining(termId: string, available: number) {
  amounts[termId] = Math.max(available, 0);
}

async function save() {
  if (!form.orderId) {
    message.warning('請先選擇對應訂單');
    return;
  }
  if (!form.shipmentNo.trim()) {
    message.warning('請輸入出貨單號');
    return;
  }
  const allocations = termRows.value
    .filter((term) => (term.input ?? 0) > 0)
    .map((term) => ({ orderPaymentTermId: term.id, amount: term.input! }));
  if (!allocations.length) {
    message.warning('請至少分配一期付款條件的金額');
    return;
  }

  saving.value = true;
  try {
    const saved = await saveShipmentApi(props.projectId, {
      id: form.id,
      orderId: form.orderId,
      shipmentNo: form.shipmentNo.trim(),
      shipDate: form.date.format('YYYY-MM-DD'),
      status: form.status,
      receiverName: form.receiverName.trim() || null,
      deliveryAddress: form.deliveryAddress.trim() || null,
      trackingNo: form.trackingNo.trim() || null,
      note: form.note.trim() || null,
      allocations,
    });
    const failed: string[] = [];
    if (!form.id && pendingFiles.value.length) {
      for (const file of pendingFiles.value) {
        try {
          await uploadAttachment('shipment', saved.id, file, '簽收單', () => {});
        } catch (error) {
          failed.push(`${file.name}（${(error as Error).message}）`);
        }
      }
    }
    if (failed.length) {
      message.warning(`出貨單已儲存，但以下附件上傳失敗，請編輯補傳：${failed.join('、')}`, 8);
    } else {
      message.success('出貨單已儲存');
    }
    pendingFiles.value = [];
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: ['shipments', props.projectId] }),
      queryClient.invalidateQueries({ queryKey: ['order'] }),
      queryClient.invalidateQueries({ queryKey: ['orders', props.projectId] }),
    ]);
    emit('saved');
    emit('close');
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    saving.value = false;
  }
}

const { token } = theme.useToken();
const vars = computed(() => ({
  '--sf-border': token.value.colorBorderSecondary,
  '--sf-fill': token.value.colorFillQuaternary,
  '--sf-primary': token.value.colorPrimary,
  '--sf-primary-bg': `color-mix(in srgb, ${token.value.colorPrimary} 8%, ${token.value.colorBgContainer})`,
  '--sf-muted': token.value.colorTextSecondary,
}));
</script>

<template>
  <a-modal
    :open="open"
    :title="form.id ? '編輯出貨單' : '新增出貨單'"
    :confirm-loading="saving"
    ok-text="儲存"
    cancel-text="取消"
    :width="780"
    @ok="save"
    @cancel="emit('close')"
  >
    <div :style="vars">
      <a-alert
        v-if="isOrderCancelled"
        type="warning"
        show-icon
        message="所屬訂單已取消，此出貨單無法設為已出貨或已簽收狀態。"
        class="mb-12"
      />

      <div v-if="orderDetail.data.value" class="order-banner">
        <div>
          <span class="muted">對應訂單：</span>
          <strong>{{ orderDetail.data.value.orderNo }}</strong>
          <a-tag class="ml-6 app-display-tag">{{ orderDetail.data.value.taxIncluded ? '付款條件為含稅基準' : '付款條件為未稅基準' }}</a-tag>
        </div>
        <div class="num muted">
          訂單含稅總額 {{ formatMoney(orderDetail.data.value.total) }}
        </div>
      </div>

      <a-form layout="vertical">
        <a-row :gutter="12">
          <a-col :span="12">
            <a-form-item label="出貨單號" required>
              <a-input v-model:value="form.shipmentNo" placeholder="例如 DN-001" />
            </a-form-item>
          </a-col>
          <a-col :span="12">
            <a-form-item label="出貨日期（決定營收認列月份）" required>
              <a-date-picker v-model:value="form.date" :allow-clear="false" style="width: 100%" />
            </a-form-item>
          </a-col>

          <a-col v-if="form.orderId" :span="24">
            <a-form-item
              label="本次出貨對應的訂單付款條件"
              required
              extra="一張出貨單可同時分配多期；各期有效出貨單分配合計不可超過該期約定金額。"
            >
              <a-spin :spinning="orderDetail.isFetching.value">
                <div class="terms">
                  <div class="term-head">
                    <span>期別與付款條件</span>
                    <span>交貨條件</span>
                    <span class="num">尚可分配</span>
                    <span class="num">本次分配金額</span>
                  </div>
                  <div
                    v-for="term in termRows"
                    :key="term.id"
                    class="term-block"
                    :class="{ preferred: term.preferred }"
                  >
                    <div class="term-row">
                      <span>
                        <strong>#{{ term.number }} {{ term.description }}</strong>
                        <span class="muted">（{{ formatMoney(term.amount) }}）</span>
                        <span class="muted count">已開 {{ term.shipmentCount }} 張</span>
                      </span>
                      <span class="muted pre">{{ term.deliveryTerms || '—' }}</span>
                      <span class="num">
                        {{ formatMoney(term.available) }}
                        <a v-if="term.available > 0 && !isOrderCancelled" class="fill" @click="fillRemaining(term.id, term.available)">全帶</a>
                      </span>
                      <span class="num">
                        <a-input-number
                          v-if="term.available > 0"
                          v-model:value="amounts[term.id]"
                          :min="0"
                          style="width: 100%"
                          :status="term.over ? 'error' : undefined"
                        />
                        <div v-if="term.over" class="error">超過可分配餘額</div>
                      </span>
                    </div>

                    <div v-if="term.shipments.length" class="existing">
                      <div v-for="line in term.shipments" :key="line.shipmentId" class="existing-line" :class="{ muted: !line.counted }">
                        <a @click="previewShipmentId = line.shipmentId">{{ line.shipmentNo }}</a>
                        <span>{{ line.shipDate }}</span>
                        <span>
                          <a-tag class="app-display-tag" :color="statusLabels[line.status]?.[1]">{{ statusLabels[line.status]?.[0] ?? line.status }}</a-tag>
                          <a-tag class="app-display-tag" v-if="line.shipmentId === form.id" color="gold">本張</a-tag>
                        </span>
                        <span class="num">{{ formatMoney(line.amount) }}<span v-if="!line.counted">（不佔額度）</span></span>
                      </div>
                    </div>
                  </div>

                  <div class="amount-preview">
                    <div class="preview-box">
                      <span class="muted">折算未稅金額</span>
                      <strong class="num">{{ formatMoney(previewAmounts.net) }}</strong>
                    </div>
                    <div class="preview-box highlight">
                      <span class="muted">折算含稅金額</span>
                      <strong class="num">{{ formatMoney(previewAmounts.total) }}</strong>
                    </div>
                  </div>
                </div>
              </a-spin>
            </a-form-item>
          </a-col>

          <a-col :span="8">
            <a-form-item label="出貨狀態">
              <a-select v-model:value="form.status" :options="statusOptions" />
            </a-form-item>
          </a-col>
          <a-col :span="8">
            <a-form-item label="收貨人">
              <a-input v-model:value="form.receiverName" placeholder="選填" />
            </a-form-item>
          </a-col>
          <a-col :span="8">
            <a-form-item label="物流單號">
              <a-input v-model:value="form.trackingNo" placeholder="貨運或快遞追蹤碼" />
            </a-form-item>
          </a-col>
          <a-col :span="12">
            <a-form-item label="送貨地址">
              <a-input v-model:value="form.deliveryAddress" placeholder="選填" />
            </a-form-item>
          </a-col>
          <a-col :span="12">
            <a-form-item label="備註">
              <a-input v-model:value="form.note" placeholder="選填" />
            </a-form-item>
          </a-col>

          <a-col :span="24">
            <a-form-item label="上傳附件（如簽收單、出貨明細，支援多檔）">
              <AttachmentDropzone
                v-model:pending-files="pendingFiles"
                owner-type="shipment"
                :owner-id="form.id"
                category="簽收單"
                @changed="emit('changed')"
              />
            </a-form-item>
          </a-col>
        </a-row>
      </a-form>
    </div>
  </a-modal>

  <ShipmentPreviewModal :open="!!previewShipmentId" :shipment-id="previewShipmentId" @close="previewShipmentId = null" />
</template>

<style scoped>
.mb-12 {
  margin-bottom: 12px;
}
.ml-6 {
  margin-left: 6px;
}
.order-banner {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  padding: 8px 12px;
  margin-bottom: 14px;
  border-radius: 8px;
  background: var(--sf-fill);
  border: 1px solid var(--sf-border);
}
.terms {
  border: 1px solid var(--sf-border);
  border-radius: 8px;
  padding: 10px 12px;
}
.term-head,
.term-row {
  display: grid;
  grid-template-columns: minmax(0, 1.3fr) minmax(0, 0.9fr) 115px 150px;
  gap: 8px;
  align-items: start;
}
.term-head {
  color: var(--sf-muted);
  font-size: 12px;
  padding-bottom: 6px;
  border-bottom: 1px solid var(--sf-border);
}
.term-block {
  padding: 8px 4px;
  border-bottom: 1px dashed var(--sf-border);
}
.term-block.preferred {
  background: var(--sf-primary-bg);
  border-radius: 6px;
  padding-left: 8px;
  padding-right: 8px;
}
.count {
  display: inline-block;
  margin-left: 6px;
  font-size: 12px;
  white-space: nowrap;
}
.existing {
  margin-top: 6px;
  padding: 6px 8px;
  background: var(--sf-fill);
  border-radius: 6px;
}
.existing-line {
  display: grid;
  grid-template-columns: minmax(0, 1.2fr) 96px 120px 1fr;
  align-items: center;
  gap: 8px;
  font-size: 12px;
  line-height: 24px;
}
.amount-preview {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px;
  margin-top: 10px;
}
.preview-box {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 8px 12px;
  border-radius: 6px;
  background: var(--sf-fill);
  border: 1px solid var(--sf-border);
}
.preview-box.highlight {
  background: var(--sf-primary-bg);
  color: var(--sf-primary);
}
.num {
  text-align: right;
  font-variant-numeric: tabular-nums;
}
.muted {
  color: var(--sf-muted);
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
</style>
