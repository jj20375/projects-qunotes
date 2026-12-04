<script setup lang="ts">
/**
 * @component ProjectProfitTab
 * 專案「成本與損益」分頁：呈現預估毛利 vs. 實際毛利、成本執行率超支警示、各類別支出統計，
 * 並以共用 DataTable 提供成本支出的新增、編輯、刪除與後端篩選排序分頁。
 */
import { computed, reactive, ref, watch } from 'vue';
import dayjs, { type Dayjs } from 'dayjs';
import { message, Modal } from 'ant-design-vue';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/vue-query';
import DataTable, { type TableChange } from '@/app/components/DataTable.vue';
import { dataColumns, paramsToSorting } from '@/shared/table/data-table';
import type { ProjectDetail } from '@/shared/services/business-service';
import {
  createProjectExpenseApi,
  deleteProjectExpenseApi,
  EXPENSE_CATEGORY_COLORS,
  EXPENSE_CATEGORY_LABELS,
  getProjectProfitApi,
  updateProjectExpenseApi,
  type ExpenseCategory,
  type ProjectExpenseRow,
} from '@/shared/services/project-profit-service';
import { formatMoney } from '@/shared/types/business';

const props = defineProps<{ project: ProjectDetail }>();
const queryClient = useQueryClient();

const query = reactive({
  category: '' as ExpenseCategory | '',
  keyword: '',
  sort: null as string | null,
  desc: true,
  page: 1,
  pageSize: 20,
});
const searchInput = ref('');
let searchTimer: ReturnType<typeof setTimeout> | undefined;

watch(searchInput, (value) => {
  clearTimeout(searchTimer);
  searchTimer = setTimeout(() => {
    query.keyword = value;
    query.page = 1;
  }, 300);
});

const profitQuery = useQuery({
  queryKey: ['project-profit', props.project.id, query],
  queryFn: () => getProjectProfitApi(props.project.id, { ...query }),
  placeholderData: keepPreviousData,
});

const data = computed(() => profitQuery.data.value);
const summary = computed(() => data.value?.summary);
const sorting = computed(() => paramsToSorting(query.sort, query.desc, 'expenseDate'));

// 計算依據拆成標題與報價單號清單，報價單號才能一個一個條列，不會擠成一長串。
const basisLabel = computed((): { title: string; quotes: string[] } => {
  const quotes = data.value?.baselineQuotes ?? [];
  if (quotes.length === 0) return { title: '尚無報價單', quotes: [] };
  const labels = quotes.map((quote) => (quote.revisionNo > 0 ? `${quote.quoteNo}-R${quote.revisionNo}` : quote.quoteNo));
  if (summary.value?.basis !== 'accepted') return { title: '最新報價（尚未定案）', quotes: [labels[0]] };
  return { title: quotes.length === 1 ? '定案報價' : `${quotes.length} 份定案報價合計`, quotes: labels };
});

const marginDiff = computed(() => {
  const s = summary.value;
  if (!s || s.estimatedMarginRate === null || s.actualMarginRate === null) return null;
  return Math.round((s.actualMarginRate - s.estimatedMarginRate) * 10) / 10;
});

function formatRate(rate: number | null | undefined): string {
  return rate === null || rate === undefined ? '—' : `${rate.toFixed(1)}%`;
}

function toggleCategory(category: ExpenseCategory) {
  query.category = query.category === category ? '' : category;
  query.page = 1;
}

function onTableChange(change: TableChange) {
  query.page = change.page;
  query.pageSize = change.pageSize;
  query.sort = change.sort;
  query.desc = change.desc;
}

const col = dataColumns<ProjectExpenseRow>();
const columns = [
  col.accessor('expenseDate', { header: '支出日期', enableSorting: true, meta: { width: 120 } }),
  col.accessor('category', { header: '類別', enableSorting: true, meta: { width: 110 } }),
  col.accessor('description', { header: '支出摘要', meta: { width: 220 } }),
  col.accessor('vendorName', { header: '廠商／對象', meta: { width: 150 } }),
  col.accessor('invoiceNo', { header: '憑證／發票號碼', meta: { width: 135 } }),
  col.accessor('amount', { header: '未稅金額', enableSorting: true, meta: { width: 125, align: 'right' } }),
  col.accessor('taxAmount', { header: '稅額', meta: { width: 100, align: 'right' } }),
  col.accessor('totalAmount', { header: '含稅合計', enableSorting: true, meta: { width: 125, align: 'right' } }),
  col.accessor('createdByName', { header: '登記人', meta: { width: 95 } }),
  col.display({ id: 'actions', header: '', meta: { width: 110, align: 'right', fixed: 'right' } }),
];

// ---------- 新增／編輯成本支出表單 ----------
const modalOpen = ref(false);
const editingId = ref<string | null>(null);
const saving = ref(false);
const autoTax = ref(true);

const form = reactive({
  category: 'material' as ExpenseCategory,
  expenseDate: dayjs() as Dayjs | undefined,
  vendorName: '',
  description: '',
  amount: 0,
  taxAmount: 0,
  invoiceNo: '',
  note: '',
});

watch(
  () => [form.amount, autoTax.value] as const,
  ([amount, enabled]) => {
    if (enabled) {
      const safe = Number.isFinite(amount) && amount > 0 ? amount : 0;
      form.taxAmount = Math.round(safe * 0.05);
    }
  },
);

const previewTotal = computed(() => {
  const a = Number.isFinite(form.amount) ? form.amount : 0;
  const t = Number.isFinite(form.taxAmount) ? form.taxAmount : 0;
  return a + t;
});

function openCreate() {
  editingId.value = null;
  autoTax.value = true;
  Object.assign(form, {
    category: 'material' as ExpenseCategory,
    expenseDate: dayjs(),
    vendorName: '',
    description: '',
    amount: 0,
    taxAmount: 0,
    invoiceNo: '',
    note: '',
  });
  modalOpen.value = true;
}

function openEdit(row: ProjectExpenseRow) {
  editingId.value = row.id;
  autoTax.value = false;
  Object.assign(form, {
    category: row.category,
    expenseDate: dayjs(row.expenseDate),
    vendorName: row.vendorName ?? '',
    description: row.description,
    amount: row.amount,
    taxAmount: row.taxAmount,
    invoiceNo: row.invoiceNo ?? '',
    note: row.note ?? '',
  });
  modalOpen.value = true;
}

async function submitForm() {
  if (!form.expenseDate) {
    message.warning('請選擇支出日期');
    return;
  }
  if (!form.description.trim()) {
    message.warning('請輸入支出項目摘要');
    return;
  }
  if ((form.amount ?? 0) < 0 || (form.taxAmount ?? 0) < 0) {
    message.warning('金額與稅額不可小於 0');
    return;
  }
  if ((form.amount ?? 0) === 0 && (form.taxAmount ?? 0) === 0) {
    message.warning('未稅金額與稅額不可同時為 0');
    return;
  }

  saving.value = true;
  try {
    const payload = {
      category: form.category,
      expenseDate: form.expenseDate.format('YYYY-MM-DD'),
      vendorName: form.vendorName.trim() || null,
      description: form.description.trim(),
      amount: form.amount ?? 0,
      taxAmount: form.taxAmount ?? 0,
      invoiceNo: form.invoiceNo.trim() || null,
      note: form.note.trim() || null,
    };
    if (editingId.value) {
      await updateProjectExpenseApi(props.project.id, editingId.value, payload);
      message.success('已更新成本支出');
    } else {
      await createProjectExpenseApi(props.project.id, payload);
      message.success('已新增成本支出');
    }
    modalOpen.value = false;
    await queryClient.invalidateQueries({ queryKey: ['project-profit', props.project.id] });
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    saving.value = false;
  }
}

function confirmDelete(row: ProjectExpenseRow) {
  Modal.confirm({
    title: `刪除支出「${row.description}」？`,
    content: `金額 ${formatMoney(row.amount)}（未稅）將從實際成本移除，操作會留下稽核紀錄。`,
    okType: 'danger',
    onOk: async () => {
      try {
        await deleteProjectExpenseApi(props.project.id, row.id);
        message.success('已刪除成本支出');
        await queryClient.invalidateQueries({ queryKey: ['project-profit', props.project.id] });
      } catch (error) {
        message.error((error as Error).message);
      }
    },
  });
}
</script>

<template>
  <a-skeleton v-if="!data && profitQuery.isLoading.value" active />
  <a-alert
    v-else-if="profitQuery.error.value"
    type="error"
    show-icon
    :message="(profitQuery.error.value as Error).message"
  />
  <div v-else-if="data && summary" class="profit-wrap">
    <a-alert
      v-if="summary.isOverBudget"
      type="error"
      show-icon
      banner
      message="實際成本已超過預估成本"
      :description="`目前累計實際成本 ${formatMoney(summary.actualCost)}，預估成本 ${formatMoney(summary.estimatedCost)}（成本執行率 ${formatRate(summary.costUtilizationRate)}），請檢視採購或外包費用。`"
    />

    <div class="kpi-grid">
      <div class="kpi-card">
        <div class="kpi-label">預估毛利（未稅）</div>
        <div class="kpi-value">{{ formatMoney(summary.estimatedProfit) }}</div>
        <ul class="kpi-list">
          <li><span class="k">毛利率</span><strong class="v">{{ formatRate(summary.estimatedMarginRate) }}</strong></li>
          <li><span class="k">預估收入</span><span class="v">{{ formatMoney(summary.estimatedRevenue) }}</span></li>
          <li><span class="k">預估成本</span><span class="v">{{ formatMoney(summary.estimatedCost) }}</span></li>
          <li class="basis">
            <span class="k">計算依據</span>
            <span class="v">{{ basisLabel.title }}</span>
            <div v-if="basisLabel.quotes.length" class="quote-nos">
              <span v-for="no in basisLabel.quotes" :key="no" class="quote-no">{{ no }}</span>
            </div>
          </li>
        </ul>
      </div>

      <div class="kpi-card" :class="{ warn: summary.actualProfit < 0 }">
        <div class="kpi-label">實際毛利（未稅）</div>
        <div class="kpi-value" :class="{ negative: summary.actualProfit < 0 }">
          {{ formatMoney(summary.actualProfit) }}
        </div>
        <ul class="kpi-list">
          <li>
            <span class="k">毛利率</span>
            <span class="v">
              <strong>{{ formatRate(summary.actualMarginRate) }}</strong>
              <a-tag v-if="marginDiff !== null" :color="marginDiff >= 0 ? 'green' : 'red'" class="diff-tag app-display-tag">
                {{ marginDiff >= 0 ? `+${marginDiff.toFixed(1)}%` : `${marginDiff.toFixed(1)}%` }}
              </a-tag>
            </span>
          </li>
          <li><span class="k">{{ summary.basis === 'accepted' ? '定案收入' : '已出貨收入' }}</span><span class="v">{{ formatMoney(summary.contractRevenue) }}</span></li>
          <li><span class="k">實際成本</span><span class="v">{{ formatMoney(summary.actualCost) }}</span></li>
          <li v-if="summary.estimatedCost > 0">
            <span class="k">與預估成本相比</span>
            <span class="v" :class="{ negative: summary.actualCost > summary.estimatedCost }">
              {{ summary.actualCost > summary.estimatedCost ? '超支' : '節省' }} {{ formatMoney(Math.abs(summary.actualCost - summary.estimatedCost)) }}
            </span>
          </li>
        </ul>
      </div>

      <div class="kpi-card" :class="{ warn: summary.isOverBudget }">
        <div class="kpi-label">
          實際成本與執行率
          <a-tag class="app-display-tag" v-if="summary.isOverBudget" color="red" style="margin-left: 6px">已超支</a-tag>
        </div>
        <div class="kpi-value">{{ formatMoney(summary.actualCost) }}</div>
        <a-progress
          v-if="summary.costUtilizationRate !== null"
          :percent="Math.min(summary.costUtilizationRate, 100)"
          :status="summary.isOverBudget ? 'exception' : summary.costUtilizationRate >= 85 ? 'active' : 'normal'"
          :format="() => formatRate(summary?.costUtilizationRate)"
          size="small"
          style="margin: 6px 0 4px"
        />
        <ul class="kpi-list">
          <li><span class="k">預估成本</span><span class="v">{{ formatMoney(summary.estimatedCost) }}</span></li>
          <li><span class="k">含稅總支出</span><span class="v">{{ formatMoney(summary.actualCostTaxIncluded) }}</span></li>
        </ul>
      </div>

      <div class="kpi-card">
        <div class="kpi-label">已出貨實質損益</div>
        <div class="kpi-value" :class="{ negative: summary.shippedProfit < 0 }">
          {{ formatMoney(summary.shippedProfit) }}
        </div>
        <ul class="kpi-list">
          <li><span class="k">已出貨入帳（未稅）</span><span class="v">{{ formatMoney(summary.shippedRevenue) }}</span></li>
          <li><span class="k">實際成本</span><span class="v">{{ formatMoney(summary.actualCost) }}</span></li>
          <li><span class="k">已開票核對（未稅）</span><span class="v">{{ formatMoney(summary.invoicedRevenue) }}</span></li>
        </ul>
      </div>
    </div>

    <div class="category-strip">
      <button
        v-for="item in data.byCategory"
        :key="item.category"
        type="button"
        class="category-pill"
        :class="{ active: query.category === item.category }"
        @click="toggleCategory(item.category)"
      >
        <a-tag :color="EXPENSE_CATEGORY_COLORS[item.category]" style="margin: 0">
          {{ EXPENSE_CATEGORY_LABELS[item.category] }}
        </a-tag>
        <span class="cat-amount">{{ formatMoney(item.amount) }}</span>
        <span class="cat-count">{{ item.count }} 筆</span>
      </button>
    </div>

    <div class="toolbar">
      <a-space wrap>
        <a-select
          v-model:value="query.category"
          style="width: 140px"
          @change="query.page = 1"
        >
          <a-select-option value="">全部類別</a-select-option>
          <a-select-option v-for="(label, key) in EXPENSE_CATEGORY_LABELS" :key="key" :value="key">
            {{ label }}
          </a-select-option>
        </a-select>
        <a-input-search
          v-model:value="searchInput"
          placeholder="搜尋摘要、廠商、發票號碼或備註"
          allow-clear
          style="width: 260px"
        />
      </a-space>
      <a-button v-if="data.canWrite" type="primary" @click="openCreate">新增成本支出</a-button>
    </div>

    <DataTable
      :data="data.expenses.items"
      :columns="columns"
      row-key="id"
      :loading="profitQuery.isFetching.value"
      :sorting="sorting"
      :scroll-x="1100"
      :pagination="{
        page: data.expenses.page,
        pageSize: data.expenses.pageSize,
        total: data.expenses.total,
        showSizeChanger: true,
        showTotal: (total) => `共 ${total} 筆支出`,
      }"
      empty-text="尚未登記任何成本支出"
      @change="onTableChange"
    >
      <template #cell="{ columnId, record }">
        <template v-if="columnId === 'category'">
          <a-tag class="app-display-tag" :color="EXPENSE_CATEGORY_COLORS[record.category]">
            {{ EXPENSE_CATEGORY_LABELS[record.category] }}
          </a-tag>
        </template>
        <template v-else-if="columnId === 'description'">
          <div>{{ record.description }}</div>
          <div v-if="record.note" class="note-sub">{{ record.note }}</div>
        </template>
        <template v-else-if="columnId === 'vendorName'">
          {{ record.vendorName || '—' }}
        </template>
        <template v-else-if="columnId === 'invoiceNo'">
          {{ record.invoiceNo || '—' }}
        </template>
        <template v-else-if="columnId === 'amount'">
          {{ formatMoney(record.amount) }}
        </template>
        <template v-else-if="columnId === 'taxAmount'">
          {{ formatMoney(record.taxAmount) }}
        </template>
        <template v-else-if="columnId === 'totalAmount'">
          <strong>{{ formatMoney(record.totalAmount) }}</strong>
        </template>
        <template v-else-if="columnId === 'actions'">
          <a-space v-if="data.canWrite" :size="4">
            <a-button type="link" size="small" @click="openEdit(record)">編輯</a-button>
            <a-button type="link" size="small" danger @click="confirmDelete(record)">刪除</a-button>
          </a-space>
        </template>
      </template>
    </DataTable>

    <a-modal
      :open="modalOpen"
      :title="editingId ? '編輯成本支出' : '新增成本支出'"
      :confirm-loading="saving"
      ok-text="儲存"
      cancel-text="取消"
      width="560px"
      @ok="submitForm"
      @cancel="modalOpen = false"
    >
      <a-form layout="vertical">
        <a-row :gutter="12">
          <a-col :span="12">
            <a-form-item label="支出類別" required>
              <a-select v-model:value="form.category">
                <a-select-option v-for="(label, key) in EXPENSE_CATEGORY_LABELS" :key="key" :value="key">
                  {{ label }}
                </a-select-option>
              </a-select>
            </a-form-item>
          </a-col>
          <a-col :span="12">
            <a-form-item label="支出日期" required>
              <a-date-picker v-model:value="form.expenseDate" style="width: 100%" />
            </a-form-item>
          </a-col>
        </a-row>
        <a-form-item label="支出項目摘要" required>
          <a-input v-model:value="form.description" :maxlength="300" placeholder="例如：網路交換器採購、現場佈線外包" />
        </a-form-item>
        <a-row :gutter="12">
          <a-col :span="12">
            <a-form-item label="廠商／收款對象">
              <a-input v-model:value="form.vendorName" :maxlength="200" placeholder="廠商名稱或個人姓名" />
            </a-form-item>
          </a-col>
          <a-col :span="12">
            <a-form-item label="進項發票／憑證編號">
              <a-input v-model:value="form.invoiceNo" :maxlength="50" placeholder="例如：AB-12345678" />
            </a-form-item>
          </a-col>
        </a-row>
        <a-row :gutter="12">
          <a-col :span="10">
            <a-form-item label="未稅金額" required>
              <a-input-number v-model:value="form.amount" :min="0" :precision="2" style="width: 100%" />
            </a-form-item>
          </a-col>
          <a-col :span="8">
            <a-form-item label="進項稅額">
              <a-input-number v-model:value="form.taxAmount" :min="0" :precision="2" :disabled="autoTax" style="width: 100%" />
            </a-form-item>
          </a-col>
          <a-col :span="6">
            <a-form-item label="含稅試算">
              <div class="total-preview">{{ formatMoney(previewTotal) }}</div>
            </a-form-item>
          </a-col>
        </a-row>
        <div style="margin: -10px 0 12px">
          <a-checkbox v-model:checked="autoTax">自動計算 5% 營業稅（儲存時由後端重算合計）</a-checkbox>
        </div>
        <a-form-item label="備註">
          <a-textarea v-model:value="form.note" :rows="2" :maxlength="2000" placeholder="選填補充說明" />
        </a-form-item>
      </a-form>
    </a-modal>
  </div>
</template>

<style scoped>
.profit-wrap {
  display: flex;
  flex-direction: column;
  gap: 16px;
}
.kpi-grid {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 12px;
}
@media (max-width: 1100px) {
  .kpi-grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}
@media (max-width: 600px) {
  .kpi-grid {
    grid-template-columns: 1fr;
  }
}
.kpi-card {
  background: #fafafa;
  border: 1px solid #f0f0f0;
  border-radius: 8px;
  padding: 14px 16px;
}
.kpi-card.warn {
  background: #fff2f0;
  border-color: #ffccc7;
}
.kpi-label {
  font-size: 13px;
  color: #595959;
  margin-bottom: 4px;
}
.kpi-value {
  font-size: 22px;
  font-weight: 700;
  color: #1f1f1f;
  line-height: 1.3;
}
.kpi-value.negative {
  color: #cf1322;
}
/* 卡片下半部一律用「項目 ……… 數值」的條列：項目靠左、數值靠右對齊，各卡片之間才比得齊。 */
.kpi-list {
  list-style: none;
  margin: 8px 0 0;
  padding: 8px 0 0;
  border-top: 1px dashed #e8e8e8;
  font-size: 12px;
}
.kpi-list li {
  display: flex;
  justify-content: space-between;
  align-items: baseline;
  gap: 12px;
  padding: 2px 0;
}
.kpi-list .k {
  color: #8c8c8c;
  white-space: nowrap;
}
.kpi-list .v {
  color: #262626;
  font-variant-numeric: tabular-nums;
  text-align: right;
}
.kpi-list .v.negative {
  color: #cf1322;
  font-weight: 600;
}
.kpi-list .basis {
  flex-wrap: wrap;
}
.quote-nos {
  flex: 0 0 100%;
  display: flex;
  flex-wrap: wrap;
  justify-content: flex-end;
  gap: 4px;
  margin-top: 2px;
}
.quote-no {
  padding: 0 6px;
  border-radius: 4px;
  background: #f5f5f5;
  color: #595959;
  font-size: 11px;
  line-height: 18px;
  font-variant-numeric: tabular-nums;
}
.diff-tag {
  margin: 0 0 0 6px;
}
.category-strip {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}
.category-pill {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  padding: 6px 12px;
  border-radius: 8px;
  border: 1px solid #e8e8e8;
  background: #fff;
  cursor: pointer;
  transition: border-color 0.15s, background-color 0.15s;
}
.category-pill:hover {
  border-color: #91caff;
}
.category-pill.active {
  border-color: #1677ff;
  background: #e6f4ff;
}
.cat-amount {
  font-weight: 600;
  color: #1f1f1f;
}
.cat-count {
  font-size: 12px;
  color: #8c8c8c;
}
.toolbar {
  display: flex;
  justify-content: space-between;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px;
}
.note-sub {
  font-size: 12px;
  color: #8c8c8c;
  margin-top: 2px;
}
.total-preview {
  height: 32px;
  line-height: 32px;
  font-weight: 600;
  color: #1f1f1f;
}
</style>
