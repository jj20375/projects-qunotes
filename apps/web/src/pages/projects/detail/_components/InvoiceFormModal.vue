<script setup lang="ts">
/**
 * @component InvoiceFormModal
 * 新增／編輯發票彈窗：
 * - 新增時自動帶入當前選中訂單（含訂單稅率與客戶抬頭／統編提示），並提供「帶入待補開發票金額」與「帶入訂單未開餘額」快捷鈕。
 * - 即時查重發票號碼（lookupInvoiceNoApi），重複時可開啟 InvoicePreviewDrawer 對照。
 * - 若編輯已有收款紀錄的發票，防呆限制修改後的含稅總額不可低於已收款金額。
 * - 底部整合 AttachmentDropzone 支援多檔拖曳與佇列上傳。
 */
import { computed, reactive, ref, watch } from 'vue';
import dayjs, { type Dayjs } from 'dayjs';
import { message, theme } from 'ant-design-vue';
import { useQueryClient } from '@tanstack/vue-query';
import AttachmentDropzone from '@/app/components/AttachmentDropzone.vue';
import InvoicePreviewDrawer from '@/app/components/InvoicePreviewDrawer.vue';
import OrderSelect from '@/app/components/OrderSelect.vue';
import type { RemoteOption } from '@/app/components/RemoteSelect.vue';
import { useMe } from '@/app/composables/use-me';
import { useAutoTax } from '@/app/composables/use-auto-tax';
import type { ProjectDetail } from '@/shared/services/business-service';
import {
  listOrdersApi,
  lookupInvoiceNoApi,
  saveInvoiceApi,
  uploadAttachment,
  type Invoice,
  type InvoiceLookup,
  type Order,
} from '@/shared/services/document-service';
import { formatMoney } from '@/shared/types/business';

const props = defineProps<{
  open: boolean;
  project: ProjectDetail;
  defaultOrder: Order | null;
  invoice: Invoice | null;
}>();
const emit = defineEmits<{
  close: [];
  saved: [];
  changed: [];
}>();

const { can } = useMe();
const queryClient = useQueryClient();
const saving = ref(false);
const pendingFiles = ref<File[]>([]);
const selectedOrderRaw = ref<Order | null>(null);

const typeLabels = { duplicate: '二聯式', triplicate: '三聯式', e_invoice: '電子發票' };

const form = reactive<{
  id?: string;
  orderId?: string | null;
  orderNo?: string | null;
  invoiceNo: string;
  date: Dayjs;
  due: Dayjs | null;
  invoiceType: Invoice['invoiceType'];
  buyerName: string;
  buyerTaxId: string;
  salesAmount: number | undefined;
  taxAmount: number | undefined;
  note: string;
  paidAmount: number;
}>({
  invoiceNo: '',
  date: dayjs(),
  due: dayjs().add(30, 'day'),
  invoiceType: 'triplicate',
  buyerName: '',
  buyerTaxId: '',
  salesAmount: undefined,
  taxAmount: 0,
  note: '',
  paidAmount: 0,
});

const tax = useAutoTax(() => form.salesAmount, (value) => (form.taxAmount = value));

const fetchOrders = async (keyword: string): Promise<RemoteOption<Order>[]> =>
  (await listOrdersApi(props.project.id, { activeOnly: true, keyword, pageSize: 20 })).items.map((order) => ({
    value: order.id,
    label: `${order.orderNo}（${formatMoney(order.total)}）`,
    raw: order,
  }));

// 發票號碼公司內唯一（含已作廢）；輸入完整號碼後即時向後端查重。
const invoiceNoPattern = /^[A-Za-z]{2}-?\d{8}$/;
const duplicate = ref<InvoiceLookup | null>(null);
const checking = ref(false);
const previewOpen = ref(false);
let checkTimer: ReturnType<typeof setTimeout> | undefined;
let checkTicket = 0;

watch(
  () => form.invoiceNo,
  (value) => {
    clearTimeout(checkTimer);
    duplicate.value = null;
    const text = (value ?? '').trim();
    if (!invoiceNoPattern.test(text)) {
      checking.value = false;
      return;
    }
    checking.value = true;
    const ticket = ++checkTicket;
    checkTimer = setTimeout(async () => {
      try {
        const result = await lookupInvoiceNoApi(text, form.id);
        if (ticket === checkTicket) duplicate.value = result.exists ? result : null;
      } catch {
        // 即時查詢失敗不阻斷輸入，儲存時仍由後端檢查唯一性。
      } finally {
        if (ticket === checkTicket) checking.value = false;
      }
    }, 350);
  },
);

watch(
  () => [props.open, props.invoice, props.defaultOrder] as const,
  ([isOpen]) => {
    if (!isOpen) return;
    clearTimeout(checkTimer);
    duplicate.value = null;
    checking.value = false;
    pendingFiles.value = [];

    const row = props.invoice;
    if (row) {
      form.id = row.id;
      form.orderId = row.orderId;
      form.orderNo = row.orderNo;
      form.invoiceNo = row.invoiceNo;
      form.date = dayjs(row.invoiceDate);
      form.due = row.dueDate ? dayjs(row.dueDate) : null;
      form.invoiceType = row.invoiceType;
      form.buyerName = row.buyerName ?? '';
      form.buyerTaxId = row.buyerTaxId ?? '';
      form.salesAmount = row.salesAmount;
      form.taxAmount = row.taxAmount;
      form.note = row.note ?? '';
      form.paidAmount = row.paidAmount;
      selectedOrderRaw.value = props.defaultOrder && props.defaultOrder.id === row.orderId ? props.defaultOrder : null;
      tax.reset(form.salesAmount, form.taxAmount);
    } else {
      const targetOrder = props.defaultOrder && props.defaultOrder.status !== 'cancelled' ? props.defaultOrder : null;
      selectedOrderRaw.value = targetOrder;
      form.id = undefined;
      form.orderId = targetOrder?.id ?? undefined;
      form.orderNo = targetOrder?.orderNo ?? null;
      form.invoiceNo = '';
      form.date = dayjs();
      form.due = dayjs().add(30, 'day');
      form.invoiceType = 'triplicate';
      form.buyerName = '';
      form.buyerTaxId = '';
      form.note = '';
      form.paidAmount = 0;

      if (targetOrder) {
        tax.useRateOf(targetOrder.amount, targetOrder.taxAmount);
        const targetGross = (targetOrder.pendingInvoiceAmount ?? 0) > 0
          ? targetOrder.pendingInvoiceAmount!
          : Math.max(targetOrder.total - (targetOrder.invoicedAmount ?? 0), 0);
        applyGrossAmount(targetGross, targetOrder);
      } else {
        form.salesAmount = undefined;
        form.taxAmount = 0;
        tax.reset(undefined, 0);
      }
    }
  },
  { immediate: true },
);

/** 將目標含稅總額依訂單稅率反推為銷售額（未稅）與稅額，相加剛好等於目標含稅總額。 */
function applyGrossAmount(gross: number, order: Order) {
  if (gross <= 0) {
    form.salesAmount = undefined;
    form.taxAmount = 0;
    tax.reset(undefined, 0);
    return;
  }
  if (gross === order.total) {
    form.salesAmount = order.amount;
    form.taxAmount = order.taxAmount;
    tax.reset(order.amount, order.taxAmount);
    return;
  }
  const factor = order.currency === 'TWD' ? 1 : 100;
  const round = (val: number) => Math.round((val + Number.EPSILON) * factor) / factor;
  const rate = order.amount > 0 ? order.taxAmount / order.amount : 0;
  const sales = rate > 0 ? round(gross / (1 + rate)) : gross;
  const taxVal = Math.max(round(gross - sales), 0);
  form.salesAmount = sales;
  form.taxAmount = taxVal;
  tax.reset(sales, taxVal);
}

function onPickOrder(raw: unknown) {
  const order = raw as Order | undefined;
  if (!order) return;
  selectedOrderRaw.value = order;
  tax.useRateOf(order.amount, order.taxAmount);
  if (!form.salesAmount) {
    const remaining = Math.max(order.total - (order.invoicedAmount ?? 0), 0);
    applyGrossAmount(remaining > 0 ? remaining : order.total, order);
  }
}

const activeOrder = computed(() => selectedOrderRaw.value);
const remainingOrderGross = computed(() =>
  activeOrder.value ? Math.max(activeOrder.value.total - (activeOrder.value.invoicedAmount ?? 0), 0) : 0,
);
const totalInput = computed(() => (form.salesAmount ?? 0) + (form.taxAmount ?? 0));
const belowPaid = computed(() => !!form.id && form.paidAmount > 0 && totalInput.value < form.paidAmount);

async function save() {
  if (duplicate.value) {
    message.error(`發票號碼 ${duplicate.value.invoiceNo} 已登錄過，請確認號碼。`);
    return;
  }
  if (belowPaid.value) {
    message.error(`發票總額不可小於已收款金額（${formatMoney(form.paidAmount)}）。`);
    return;
  }
  saving.value = true;
  try {
    const saved = await saveInvoiceApi(props.project.id, {
      id: form.id,
      orderId: form.orderId ?? null,
      invoiceNo: form.invoiceNo,
      invoiceDate: form.date.format('YYYY-MM-DD'),
      invoiceType: form.invoiceType,
      buyerName: form.buyerName.trim() || null,
      buyerTaxId: form.buyerTaxId.trim() || null,
      salesAmount: form.salesAmount,
      taxAmount: form.taxAmount ?? 0,
      dueDate: form.due?.format('YYYY-MM-DD') ?? null,
      note: form.note.trim() || null,
    });
    const failed: string[] = [];
    if (!form.id && pendingFiles.value.length) {
      for (const file of pendingFiles.value) {
        try {
          await uploadAttachment('invoice', saved.id, file, '發票', () => {});
        } catch (error) {
          failed.push(`${file.name}（${(error as Error).message}）`);
        }
      }
    }
    if (failed.length) {
      message.warning(`發票已儲存，但以下附件上傳失敗，請編輯發票補傳：${failed.join('、')}`, 8);
    } else {
      message.success('發票已儲存');
    }
    pendingFiles.value = [];
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: ['invoices', props.project.id] }),
      queryClient.invalidateQueries({ queryKey: ['orders', props.project.id] }),
      queryClient.invalidateQueries({ queryKey: ['order'] }),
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
  '--if-border': token.value.colorBorderSecondary,
  '--if-fill': token.value.colorFillQuaternary,
  '--if-primary': token.value.colorPrimary,
  '--if-primary-bg': `color-mix(in srgb, ${token.value.colorPrimary} 8%, ${token.value.colorBgContainer})`,
  '--if-muted': token.value.colorTextSecondary,
}));
</script>

<template>
  <a-modal
    :open="open"
    :title="form.id ? '編輯發票' : '新增發票'"
    :confirm-loading="saving"
    ok-text="儲存"
    cancel-text="取消"
    :width="680"
    :ok-button-props="{ disabled: !!duplicate || checking || belowPaid }"
    @ok="save"
    @cancel="emit('close')"
  >
    <div :style="vars">
      <div v-if="activeOrder" class="order-strip">
        <div class="strip-nums">
          <span>訂單總額 <strong>{{ formatMoney(activeOrder.total) }}</strong></span>
          <span>已出貨 <strong>{{ formatMoney(activeOrder.shippedTotal) }}</strong></span>
          <span v-if="activeOrder.invoicedAmount !== null">已開票 <strong>{{ formatMoney(activeOrder.invoicedAmount) }}</strong></span>
          <span v-if="(activeOrder.pendingInvoiceAmount ?? 0) > 0" class="pending">
            待補開 <strong>{{ formatMoney(activeOrder.pendingInvoiceAmount) }}</strong>
          </span>
        </div>
        <div v-if="!form.id" class="strip-actions">
          <a v-if="(activeOrder.pendingInvoiceAmount ?? 0) > 0" @click="applyGrossAmount(activeOrder.pendingInvoiceAmount!, activeOrder)">
            帶入待補開金額
          </a>
          <a v-if="remainingOrderGross > 0 && remainingOrderGross !== activeOrder.pendingInvoiceAmount" @click="applyGrossAmount(remainingOrderGross, activeOrder)">
            帶入訂單未開餘額
          </a>
        </div>
      </div>

      <a-alert
        v-if="form.id && form.paidAmount > 0"
        type="info"
        show-icon
        :message="`此發票已累計收款 ${formatMoney(form.paidAmount)}，修改後的含稅總額不可低於已收款金額。`"
        class="mb-12"
      />

      <a-form layout="vertical">
        <a-row :gutter="12">
          <a-col v-if="can('orders', 'read')" :span="24">
            <a-form-item label="對應訂單" :required="!form.id || !!form.orderId">
              <OrderSelect
                v-model:value="form.orderId"
                :fetch="fetchOrders"
                :initial-label="form.orderNo ?? undefined"
                :current-project-id="project.id"
                placeholder="輸入訂單號碼搜尋，選擇後依訂單稅率計算"
                @pick="onPickOrder"
              />
            </a-form-item>
          </a-col>

          <a-col :span="12">
            <a-form-item
              label="發票號碼"
              required
              :extra="duplicate ? undefined : '兩碼英文加八碼數字，例如 AB-12345678'"
              :validate-status="duplicate ? 'error' : checking ? 'validating' : undefined"
              :has-feedback="checking"
            >
              <a-input v-model:value="form.invoiceNo" :maxlength="11" placeholder="AB-12345678" />
              <template v-if="duplicate" #help>
                <span class="dup">
                  {{ duplicate.invoiceNo }} 已登錄過{{ duplicate.visible ? '' : '（屬於您沒有權限檢視的專案）' }}
                  <a v-if="duplicate.visible" @click="previewOpen = true">查看這張發票</a>
                </span>
              </template>
            </a-form-item>
          </a-col>
          <a-col :span="12">
            <a-form-item label="發票日期" required>
              <a-date-picker v-model:value="form.date" :allow-clear="false" style="width: 100%" />
            </a-form-item>
          </a-col>

          <a-col :span="12">
            <a-form-item label="發票類型">
              <a-select v-model:value="form.invoiceType" :options="Object.entries(typeLabels).map(([value, label]) => ({ value, label }))" />
            </a-form-item>
          </a-col>
          <a-col :span="12">
            <a-form-item label="預計收款到期日">
              <a-date-picker v-model:value="form.due" style="width: 100%" />
            </a-form-item>
          </a-col>

          <a-col :span="12">
            <a-form-item label="買受人抬頭" extra="留空自動帶專案客戶發票抬頭">
              <a-input v-model:value="form.buyerName" />
            </a-form-item>
          </a-col>
          <a-col :span="12">
            <a-form-item label="買受人統一編號" extra="留空自動帶客戶統編">
              <a-input v-model:value="form.buyerTaxId" :maxlength="8" />
            </a-form-item>
          </a-col>

          <a-col :span="8">
            <a-form-item label="銷售額（未稅）" required>
              <a-input-number v-model:value="form.salesAmount" :min="0" style="width: 100%" />
            </a-form-item>
          </a-col>
          <a-col :span="8">
            <a-form-item label="營業稅額" extra="依銷售額自動計算，可微調">
              <a-input-number v-model:value="form.taxAmount" :min="0" style="width: 100%" @change="tax.markEdited()" />
            </a-form-item>
          </a-col>
          <a-col :span="8">
            <a-form-item label="含稅總額" :validate-status="belowPaid ? 'error' : undefined" :help="belowPaid ? '不可低於已收款金額' : undefined">
              <div class="total-box">{{ formatMoney(totalInput) }}</div>
            </a-form-item>
          </a-col>

          <a-col :span="24">
            <a-form-item label="備註">
              <a-textarea v-model:value="form.note" :rows="2" />
            </a-form-item>
          </a-col>

          <a-col :span="24">
            <a-form-item label="上傳附件（如發票掃描檔、請款單據，支援多檔）">
              <AttachmentDropzone
                v-model:pending-files="pendingFiles"
                owner-type="invoice"
                :owner-id="form.id"
                category="發票"
                @changed="emit('changed')"
              />
            </a-form-item>
          </a-col>
        </a-row>
      </a-form>
    </div>
  </a-modal>

  <InvoicePreviewDrawer :open="previewOpen" :lookup="duplicate" :current-project-id="project.id" @close="previewOpen = false" />
</template>

<style scoped>
.mb-12 {
  margin-bottom: 12px;
}
.order-strip {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px 16px;
  flex-wrap: wrap;
  padding: 8px 12px;
  margin-bottom: 14px;
  border-radius: 8px;
  background: var(--if-fill);
  border: 1px solid var(--if-border);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
.strip-nums {
  display: flex;
  gap: 14px;
  flex-wrap: wrap;
  color: var(--if-muted);
}
.strip-nums strong {
  color: inherit;
}
.pending {
  color: #ad4e00;
}
.strip-actions {
  display: flex;
  gap: 12px;
}
.total-box {
  height: 32px;
  padding: 0 11px;
  display: flex;
  align-items: center;
  justify-content: flex-end;
  border-radius: 6px;
  background: var(--if-primary-bg);
  color: var(--if-primary);
  font-weight: 700;
  font-variant-numeric: tabular-nums;
}
.dup {
  color: #ff4d4f;
}
.dup a {
  margin-left: 6px;
}
</style>
