<script setup lang="ts">
/**
 * @component QuoteItemsTable
 * 報價明細編輯：品項／分段標題／備註列、品名自動完成（品項價目）、即時金額、上下移動。
 * 金額只是即時試算，存檔後以後端重算結果為準。
 * 品項列可「鎖定單價」：議價用「調整至目標總價」分攤時，鎖定的列不會變動。
 * 欄位順序：售價相關（單價、折扣、小計）→ 備註 → 成本單價、成本小計、毛利率；成本欄位需 view_cost 權限才顯示。
 */
import { computed, ref } from 'vue';
import { LockOutlined, UnlockOutlined } from '@ant-design/icons-vue';
import type { ProductRow, QuoteItem } from '@/shared/services/quote-service';
import { searchProductsApi } from '@/shared/services/quote-service';
import { digitsOf, lineAmount, lineCost, lineMarginRate } from '@/shared/utils/quote-calc';
import { formatMoney } from '@/shared/types/business';

const props = defineProps<{
  modelValue: QuoteItem[];
  readonly: boolean;
  showCost: boolean;
  canSearchProducts: boolean;
  currency: string;
  /** 單價是否含稅：決定欄位標題寫「含稅」或「未稅」 */
  taxIncluded: boolean;
  /** 稅別（taxable、zero、exempt）：只有應稅且單價含稅時，毛利率才需要把小計還原成未稅 */
  taxType: string;
  /** 稅率百分比 */
  taxRate: number;
}>();
const emit = defineEmits<{ 'update:modelValue': [value: QuoteItem[]] }>();

const lineTypes = [
  { value: 'item', label: '品項' },
  { value: 'section', label: '分段' },
  { value: 'note', label: '備註' },
];

const productOptions = ref<{ value: string; label: string; product: ProductRow }[]>([]);
let timer: ReturnType<typeof setTimeout> | undefined;

function searchProducts(keyword: string) {
  if (!props.canSearchProducts) return;
  clearTimeout(timer);
  timer = setTimeout(async () => {
    if (!keyword.trim()) {
      productOptions.value = [];
      return;
    }
    const result = await searchProductsApi({ keyword, activeOnly: true, pageSize: 15 });
    productOptions.value = result.items.map((product) => ({
      value: product.id,
      label: `${product.code}　${product.name}${product.spec ? `（${product.spec}）` : ''}　$${formatMoney(product.defaultPrice)}`,
      product,
    }));
  }, 250);
}

function update(index: number, patch: Partial<QuoteItem>) {
  // 手動改單價（含選品項帶入）就是新的原價，不再記得「調整至目標總價」之前的單價。
  const reset = 'unitPrice' in patch ? { basePrice: undefined } : {};
  const next = props.modelValue.map((item, i) => (i === index ? { ...item, ...patch, ...reset } : item));
  emit('update:modelValue', next);
}

/** 選了價目表品項：帶入品號、品名、規格、單位、單價（與成本），數量預設 1。 */
function pickProduct(index: number, productId: unknown) {
  const option = productOptions.value.find((value) => value.value === productId);
  if (!option) return;
  const { product } = option;
  update(index, {
    productId: product.id,
    itemCode: product.code,
    name: product.name,
    spec: product.spec,
    unit: product.unit,
    unitPrice: product.defaultPrice,
    unitCost: product.defaultCost ?? props.modelValue[index].unitCost,
    quantity: props.modelValue[index].quantity ?? 1,
  });
}

function add(lineType: QuoteItem['lineType']) {
  emit('update:modelValue', [...props.modelValue, lineType === 'item' ? { lineType, name: '', quantity: 1, unitPrice: 0, discountRate: 0 } : { lineType, name: '' }]);
}

function remove(index: number) {
  emit('update:modelValue', props.modelValue.filter((_, i) => i !== index));
}

function move(index: number, offset: number) {
  const target = index + offset;
  if (target < 0 || target >= props.modelValue.length) return;
  const next = [...props.modelValue];
  [next[index], next[target]] = [next[target], next[index]];
  emit('update:modelValue', next);
}

const taxLabel = computed(() => (props.taxIncluded ? '含稅' : '未稅'));
const taxFactor = computed(() => (props.taxIncluded && props.taxType === 'taxable' ? 1 + props.taxRate / 100 : 1));

/** 單列毛利率的顯示文字：沒填成本單價或小計為 0 時顯示「—」。 */
function marginText(item: QuoteItem): string {
  const rate = lineMarginRate(item, digitsOf(props.currency), taxFactor.value);
  return rate === null ? '—' : `${rate.toFixed(1)}%`;
}

/** 單列成本小計的顯示文字：沒填成本單價時顯示「—」。 */
function costText(item: QuoteItem): string {
  const cost = lineCost(item, digitsOf(props.currency));
  return cost === null ? '—' : formatMoney(cost);
}

const itemNumber = (index: number) => props.modelValue.slice(0, index + 1).filter((item) => item.lineType === 'item').length;
</script>

<template>
  <div class="wrap">
    <table class="items" :class="{ locked: readonly }">
      <thead>
        <tr>
          <th class="no">#</th>
          <th v-if="!readonly" class="type">類型</th>
          <th class="code">品號</th>
          <th class="name">品名</th>
          <th class="spec">規格</th>
          <th class="unit">單位</th>
          <th class="num">數量</th>
          <th class="num">{{ taxLabel }}單價</th>
          <th class="pct">折扣%</th>
          <th class="amount">{{ taxLabel }}小計</th>
          <th class="remark">備註</th>
          <th v-if="showCost" class="num cost">成本單價</th>
          <th v-if="showCost" class="amount cost">成本小計</th>
          <th v-if="showCost" class="margin cost">毛利率</th>
          <th v-if="!readonly" class="ops" />
        </tr>
      </thead>
      <tbody>
        <tr v-for="(item, index) in modelValue" :key="item.id ?? index" :class="item.lineType">
          <td class="no">
            {{ item.lineType === 'item' ? itemNumber(index) : '' }}
            <LockOutlined v-if="readonly && item.lineType === 'item' && item.priceLocked" class="locked-icon" title="單價已鎖定" />
          </td>
          <td v-if="!readonly" class="type">
            <a-select :value="item.lineType" :options="lineTypes" size="small" @change="(value: unknown) => update(index, { lineType: value as QuoteItem['lineType'] })" />
          </td>
          <template v-if="item.lineType === 'item'">
            <td class="code"><a-input :value="item.itemCode" size="small" :readonly="readonly" @change="(e: Event) => update(index, { itemCode: (e.target as HTMLInputElement).value })" /></td>
            <td class="name">
              <a-auto-complete
                :value="item.name"
                :options="productOptions"
                size="small"
                :disabled="readonly"
                placeholder="輸入品名，或搜尋品項價目"
                style="width: 100%"
                @search="searchProducts"
                @select="(value: unknown) => pickProduct(index, value)"
                @change="(value: unknown) => typeof value === 'string' && !productOptions.some((option) => option.value === value) && update(index, { name: value, productId: null })"
              />
            </td>
            <td class="spec"><a-input :value="item.spec" size="small" :readonly="readonly" @change="(e: Event) => update(index, { spec: (e.target as HTMLInputElement).value })" /></td>
            <td class="unit"><a-input :value="item.unit" size="small" :readonly="readonly" @change="(e: Event) => update(index, { unit: (e.target as HTMLInputElement).value })" /></td>
            <td class="num"><a-input-number :value="item.quantity" size="small" :min="0" :readonly="readonly" @change="(value: unknown) => update(index, { quantity: value as number })" /></td>
            <td class="num"><a-input-number :value="item.unitPrice" size="small" :min="0" :readonly="readonly" @change="(value: unknown) => update(index, { unitPrice: value as number })" /></td>
            <td class="pct"><a-input-number :value="item.discountRate" size="small" :min="0" :max="100" :readonly="readonly" @change="(value: unknown) => update(index, { discountRate: value as number })" /></td>
            <td class="amount">{{ formatMoney(lineAmount(item, digitsOf(currency))) }}</td>
            <td class="remark"><a-input :value="item.remark" size="small" :readonly="readonly" @change="(e: Event) => update(index, { remark: (e.target as HTMLInputElement).value })" /></td>
            <td v-if="showCost" class="num cost"><a-input-number :value="item.unitCost" size="small" :min="0" :readonly="readonly" @change="(value: unknown) => update(index, { unitCost: value as number | null })" /></td>
            <td v-if="showCost" class="amount">{{ costText(item) }}</td>
            <td v-if="showCost" class="margin cost" :class="{ negative: (lineMarginRate(item, digitsOf(currency), taxFactor) ?? 0) < 0 }">{{ marginText(item) }}</td>
          </template>
          <template v-else>
            <td :colspan="showCost ? 12 : 9">
              <a-input
                :value="item.name"
                size="small"
                :readonly="readonly"
                :placeholder="item.lineType === 'section' ? '分段標題，例如：一、設備' : '備註文字'"
                @change="(e: Event) => update(index, { name: (e.target as HTMLInputElement).value })"
              />
            </td>
          </template>
          <td v-if="!readonly" class="ops">
            <a-button
              v-if="item.lineType === 'item'"
              size="small"
              type="text"
              :class="{ 'lock-on': item.priceLocked }"
              :title="item.priceLocked ? '單價已鎖定，調整至目標總價時不會變動；點一下解除' : '鎖定單價：調整至目標總價時不變動'"
              :aria-label="item.priceLocked ? '解除鎖定單價' : '鎖定單價'"
              @click="update(index, { priceLocked: !item.priceLocked })"
            >
              <LockOutlined v-if="item.priceLocked" />
              <UnlockOutlined v-else />
            </a-button>
            <a-button size="small" type="text" :disabled="index === 0" aria-label="上移" @click="move(index, -1)">↑</a-button>
            <a-button size="small" type="text" :disabled="index === modelValue.length - 1" aria-label="下移" @click="move(index, 1)">↓</a-button>
            <a-button size="small" type="text" danger aria-label="刪除" @click="remove(index)">✕</a-button>
          </td>
        </tr>
        <tr v-if="!modelValue.length">
          <td :colspan="15" class="empty">尚無明細</td>
        </tr>
      </tbody>
    </table>
  </div>
  <a-space v-if="!readonly" class="add">
    <a-button type="primary" @click="add('item')">新增品項</a-button>
    <a-button @click="add('section')">新增分段標題</a-button>
    <a-button @click="add('note')">新增備註列</a-button>
  </a-space>
</template>

<style scoped>
/* 鎖定時欄位仍用 readonly（可選取複製），去掉框線與底色，看起來像純文字而不是可輸入。 */
.locked :deep(.ant-input),
.locked :deep(.ant-input-number),
.locked :deep(.ant-select-selector) {
  border-color: transparent !important;
  background: transparent !important;
  box-shadow: none !important;
  color: inherit !important;
  cursor: default;
}
.wrap {
  overflow-x: auto;
}
.items {
  width: 100%;
  min-width: 1280px;
  border-collapse: collapse;
  font-size: 13px;
}
.items th,
.items td {
  border-bottom: 1px solid #f0f0f0;
  padding: 4px;
  text-align: left;
}
.items th {
  background: #fafafa;
  font-weight: 500;
  white-space: nowrap;
}
.items tr.section td {
  background: #f7f9fc;
  font-weight: 600;
}
.items tr.note td {
  background: #fffbe6;
}
.no {
  width: 40px;
  white-space: nowrap;
  text-align: center !important;
  color: #888;
}
.type {
  width: 78px;
}
.code {
  width: 96px;
}
.name {
  min-width: 200px;
}
.spec {
  width: 150px;
}
.unit {
  width: 60px;
}
.num {
  width: 104px;
}
.num :deep(.ant-input-number),
.pct :deep(.ant-input-number) {
  width: 100%;
}
.pct {
  width: 72px;
}
.amount {
  width: 100px;
  text-align: right !important;
  font-variant-numeric: tabular-nums;
}
.remark {
  width: 140px;
}
/* 成本相關欄位集中在備註之後，用淡底色和售價欄位區隔，也提醒這組資料需要成本權限。 */
.items th.cost {
  background: #f1f7ee;
}
.margin {
  width: 76px;
  text-align: right !important;
  font-variant-numeric: tabular-nums;
  color: #389e0d;
}
.margin.negative {
  color: #cf1322;
}
.ops {
  width: 128px;
  white-space: nowrap;
}
.locked-icon {
  margin-left: 2px;
  color: #1f4e79;
  font-size: 11px;
}
.ops .lock-on {
  color: #1f4e79;
}
.ops :deep(.ant-btn:not(.lock-on) .anticon-unlock) {
  color: #bbb;
}
.empty {
  text-align: center !important;
  color: #aaa;
  padding: 24px !important;
}
.add {
  margin-top: 12px;
}
</style>
