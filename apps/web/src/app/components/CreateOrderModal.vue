<script setup lang="ts">
/**
 * @component CreateOrderModal
 * 從定案報價產生訂單：客戶資料、明細、金額、付款條件一律由報價複製，這裡只填訂單日期、客戶 PO 號與備註。
 *
 * - 傳入 `quoteId`（報價頁）時直接針對該報價；只傳 `projectId`（專案訂單分頁）時，先選一份還沒有訂單的定案報價，
 *   選項與關鍵字搜尋由後端處理（`withoutOrder`）。
 * - 一份報價同時只能有一張有效訂單，重複產生時後端回 409，訊息直接顯示。
 */
import { reactive, ref, watch } from 'vue';
import dayjs, { type Dayjs } from 'dayjs';
import { message } from 'ant-design-vue';
import RemoteSelect, { type RemoteOption } from '@/app/components/RemoteSelect.vue';
import { createOrderFromQuoteApi } from '@/shared/services/document-service';
import { searchQuotesApi, type QuoteRow } from '@/shared/services/quote-service';
import { formatMoney, quoteNumber } from '@/shared/types/business';

const props = defineProps<{ open: boolean; quoteId?: string | null; quoteLabel?: string; projectId?: string }>();
const emit = defineEmits<{ close: []; created: [order: { id: string; orderNo: string }] }>();

const form = reactive<{ quoteId?: string; date: Dayjs; customerPoNo: string; note: string }>({ date: dayjs(), customerPoNo: '', note: '' });
const saving = ref(false);

watch(
  () => props.open,
  (open) => {
    if (open) Object.assign(form, { quoteId: props.quoteId ?? undefined, date: dayjs(), customerPoNo: '', note: '' });
  },
);

const fetchQuotes = async (keyword: string): Promise<RemoteOption<QuoteRow>[]> =>
  (await searchQuotesApi({ projectId: props.projectId, status: ['accepted'], latestOnly: false, withoutOrder: true, keyword, pageSize: 20 })).items.map((quote) => ({
    value: quote.id,
    label: `${quoteNumber(quote)} ${quote.title ?? ''}（${formatMoney(quote.total)}）`,
    raw: quote,
  }));

async function submit() {
  if (!form.quoteId) {
    message.warning('請選擇定案報價');
    return;
  }
  saving.value = true;
  try {
    const created = await createOrderFromQuoteApi(form.quoteId, {
      orderDate: form.date.format('YYYY-MM-DD'),
      customerPoNo: form.customerPoNo.trim() || null,
      note: form.note.trim() || null,
    });
    message.success(`已產生訂單 ${created.orderNo}`);
    emit('created', created);
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <a-modal :open="open" title="從報價產生訂單" ok-text="產生訂單" :confirm-loading="saving" @ok="submit" @cancel="emit('close')">
    <p class="muted">客戶資料、明細、金額與付款條件會完整複製報價；產生後內容鎖定，只能改訂單日期、客戶 PO 號、狀態與備註。</p>
    <a-form layout="vertical">
      <a-form-item label="定案報價" required>
        <span v-if="quoteId">{{ quoteLabel }}</span>
        <RemoteSelect v-else v-model:value="form.quoteId" :fetch="fetchQuotes" placeholder="輸入單號搜尋還沒產生訂單的定案報價" />
      </a-form-item>
      <a-row :gutter="12">
        <a-col :span="12">
          <a-form-item label="訂單日期" required><a-date-picker v-model:value="form.date" :allow-clear="false" style="width: 100%" /></a-form-item>
        </a-col>
        <a-col :span="12">
          <a-form-item label="客戶 PO 號"><a-input v-model:value="form.customerPoNo" :maxlength="100" placeholder="選填" /></a-form-item>
        </a-col>
      </a-row>
      <a-form-item label="備註"><a-textarea v-model:value="form.note" :rows="2" /></a-form-item>
    </a-form>
  </a-modal>
</template>

<style scoped>
.muted {
  color: #8c8c8c;
  font-size: 12px;
}
</style>
