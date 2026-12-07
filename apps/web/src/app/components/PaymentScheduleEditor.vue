<script setup lang="ts">
/**
 * @component PaymentScheduleEditor
 * 報價付款與交貨條件分期編輯器：每一期 = 款項說明 + 比例（%）或金額 + 該期的交貨條件（選填），可新增、刪除、上下移動。
 * 付款與交貨一期一筆（1:1）：訂單拆成多批出貨、分期請款時，每一批的付款與交貨寫在同一列。
 *
 * - 各期金額加總須等於報價總價（base）；草稿可暫存不平衡，送審時由後端擋下，這裡只負責提示「尚差／超出」。
 * - 畫面上的換算金額只作顯示，儲存的金額一律由後端依總價重算。
 * - v-model 是完整的分期清單；空白列（沒填說明也沒填數值）在送出前由父層略過。
 * - 外層以 a-form-item-rest 包住：放在 a-form-item 內時，多個輸入框不讓 Form.Item 收集。
 */
import { computed } from 'vue';
import type { QuotePaymentTerm } from '@/shared/services/quote-service';
import { digitsOf, roundAway } from '@/shared/utils/quote-calc';
import { formatMoney } from '@/shared/types/business';

const props = defineProps<{
  modelValue: QuotePaymentTerm[];
  /** 加總基準金額（單價含稅為含稅總計，否則為未稅總計） */
  base: number;
  /** 基準名稱，用在提示文字，例如「含稅總計」 */
  baseLabel: string;
  currency: string;
  readonly?: boolean;
}>();
const emit = defineEmits<{ 'update:modelValue': [value: QuotePaymentTerm[]] }>();

const rows = computed(() => props.modelValue);
const digits = computed(() => digitsOf(props.currency));

/** 各期顯示金額；與後端同規則：全比例且合計 100% 時，尾差補在最後一期。 */
const amounts = computed(() => {
  const list = rows.value;
  const values = list.map((row) => (row.inputMode === 'percent' ? roundAway((props.base * (row.percent ?? 0)) / 100, digits.value) : roundAway(row.amount ?? 0, digits.value)));
  const allPercent = list.length > 0 && list.every((row) => row.inputMode === 'percent');
  if (allPercent && list.reduce((sum, row) => sum + (row.percent ?? 0), 0) === 100) {
    values[values.length - 1] = roundAway(props.base - values.slice(0, -1).reduce((sum, value) => sum + value, 0), digits.value);
  }
  return values;
});
const sum = computed(() => roundAway(amounts.value.reduce((total, value) => total + value, 0), digits.value));
const diff = computed(() => roundAway(props.base - sum.value, digits.value));

function update(index: number, patch: Partial<QuotePaymentTerm>) {
  emit('update:modelValue', rows.value.map((row, i) => (i === index ? { ...row, ...patch } : row)));
}

/** 切換輸入方式時把目前換算結果帶過去，數字不會突然歸零。 */
function changeMode(index: number, mode: 'percent' | 'amount') {
  const row = rows.value[index];
  if (row.inputMode === mode) return;
  // 換算結果為 0 時留空，避免輸入框預填 0 讓使用者打出「030000」。
  if (mode === 'amount') update(index, { inputMode: mode, amount: amounts.value[index] || null, percent: null });
  else update(index, { inputMode: mode, percent: props.base ? roundAway((amounts.value[index] / props.base) * 100, 2) : null, amount: null });
}

function add() {
  emit('update:modelValue', [...rows.value, { description: '', inputMode: 'percent', percent: null, amount: null, deliveryTerms: null }]);
}

function remove(index: number) {
  emit('update:modelValue', rows.value.filter((_, i) => i !== index));
}

function move(index: number, offset: -1 | 1) {
  const target = index + offset;
  if (target < 0 || target >= rows.value.length) return;
  const next = [...rows.value];
  [next[index], next[target]] = [next[target], next[index]];
  emit('update:modelValue', next);
}
</script>

<template>
  <a-form-item-rest>
    <div class="schedule">
      <template v-if="readonly">
        <ol v-if="rows.length" class="schedule-list">
          <li v-for="(row, index) in rows" :key="index">
            {{ row.description }}
            <template v-if="row.inputMode === 'percent' && row.percent !== null">{{ row.percent }}%</template>：{{ currency }} {{ formatMoney(row.amount) }}
            <div v-if="row.deliveryTerms" class="pre muted">交貨：{{ row.deliveryTerms }}</div>
          </li>
        </ol>
        <span v-else class="muted">沒有分期</span>
      </template>
      <template v-else>
        <div v-for="(row, index) in rows" :key="index" class="item">
        <div class="row">
          <span class="no">{{ index + 1 }}.</span>
          <a-textarea :value="row.description" :auto-size="{ minRows: 1, maxRows: 4 }" :maxlength="200" placeholder="付款說明，例如：訂金" :aria-label="`第 ${index + 1} 期付款說明`" @update:value="(value: string) => update(index, { description: value })" />
          <a-select
            :value="row.inputMode"
            class="mode"
            :options="[{ value: 'percent', label: '比例 %' }, { value: 'amount', label: '金額' }]"
            :aria-label="`第 ${index + 1} 期輸入方式`"
            @update:value="(value: 'percent' | 'amount') => changeMode(index, value)"
          />
          <a-input-number
            v-if="row.inputMode === 'percent'"
            :value="row.percent"
            :min="0"
            :max="100"
            :precision="2"
            class="num"
            :aria-label="`第 ${index + 1} 期比例`"
            @update:value="(value: number | null) => update(index, { percent: value })"
          />
          <a-input-number
            v-else
            :value="row.amount"
            :min="0"
            :precision="digits"
            class="num"
            :aria-label="`第 ${index + 1} 期金額`"
            @update:value="(value: number | null) => update(index, { amount: value })"
          />
          <span class="calc">
            <template v-if="row.inputMode === 'percent'">= {{ formatMoney(amounts[index]) }}</template>
            <template v-else-if="base">≈ {{ roundAway((amounts[index] / base) * 100, 2) }}%</template>
          </span>
          <div class="ops">
            <a-button type="text" size="small" :disabled="index === 0" aria-label="上移" @click="move(index, -1)">↑</a-button>
            <a-button type="text" size="small" :disabled="index === rows.length - 1" aria-label="下移" @click="move(index, 1)">↓</a-button>
            <a-button type="text" size="small" danger aria-label="刪除這一期" @click="remove(index)">✕</a-button>
          </div>
        </div>
        <div class="delivery">
          <a-textarea
            :value="row.deliveryTerms ?? ''"
            :auto-size="{ minRows: 2, maxRows: 6 }"
            :maxlength="500"
            show-count
            placeholder="這一期對應的交貨條件（選填），例如：簽約後 7 天內出貨第一批"
            :aria-label="`第 ${index + 1} 期交貨條件`"
            @update:value="(value: string) => update(index, { deliveryTerms: value || null })"
          />
        </div>
        </div>
        <a-space wrap class="actions">
          <a-button size="small" type="primary" @click="add">新增一期</a-button>
          <span v-if="rows.length" :class="['summary', { bad: diff !== 0 }]">
            合計 {{ formatMoney(sum) }} ／ {{ baseLabel }} {{ formatMoney(base) }}
            <template v-if="diff !== 0">（{{ diff > 0 ? '尚差' : '超出' }} {{ formatMoney(Math.abs(diff)) }}，送審前須調整）</template>
            <template v-else>（已相符）</template>
          </span>
          <span v-else class="muted">沒有分期時不限制；加了分期後，各期付款金額加總須等於{{ baseLabel }}才能送審。每一期可填該期對應的交貨條件。</span>
        </a-space>
      </template>
    </div>
  </a-form-item-rest>
</template>

<style scoped>
.item {
  margin-bottom: 4px;
}
.row {
  display: grid;
  grid-template-columns: 28px minmax(0, 1fr) 104px 140px 110px 88px;
  gap: 8px;
  align-items: start;
  width: 100%;
  box-sizing: border-box;
}
.row > * {
  min-width: 0;
}
.delivery {
  margin-top: 6px;
  padding-left: 36px;
  padding-bottom: 14px;
}
.no,
.calc {
  padding-top: 5px;
}
.pre {
  white-space: pre-wrap;
}
.no {
  color: #595959;
  text-align: right;
  font-variant-numeric: tabular-nums;
}
.mode,
.num {
  width: 100%;
}
.calc {
  color: #595959;
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
}
.ops {
  display: flex;
  gap: 2px;
}
.actions {
  margin-top: 4px;
}
.summary {
  font-variant-numeric: tabular-nums;
}
.summary.bad {
  color: #cf1322;
}
.schedule-list {
  margin: 0;
  padding-left: 1.6em;
}
.muted {
  color: #8c8c8c;
  font-size: 12px;
}
@media (max-width: 767px) {
  .row {
    grid-template-columns: 28px minmax(0, 1fr) auto;
  }
  .row .mode,
  .row .num,
  .row .calc {
    grid-column: 2;
  }
}
</style>
