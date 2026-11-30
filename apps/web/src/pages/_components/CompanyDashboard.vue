<script setup lang="ts">
/**
 * @component CompanyDashboard
 * 戰情 Dashboard（公司範圍）：業績 KPI、月趨勢（今年 vs 去年）、季度、案件數與成交率、業務排行、到期保固、應收帳款。
 * 數字依登入者的資料範圍計算；沒有「檢視金額」權限時只顯示件數。
 */
import { computed, reactive, ref, watch } from 'vue';
import { keepPreviousData, useQuery } from '@tanstack/vue-query';
import DataTable from '@/app/components/DataTable.vue';
import EChart from '@/app/components/EChart.vue';
import UserSelect from '@/app/components/UserSelect.vue';
import { useMe } from '@/app/composables/use-me';
import { listDirectoryDepartmentsApi } from '@/shared/services/business-service';
import {
  getDashboardApi,
  getDashboardProjectStatusApi,
  getDashboardRankingApi,
  listDashboardExpiringWarrantiesApi,
  listDashboardReceivablesApi,
  type AgingFilterKey,
  type DashboardMetric,
  type DashboardReceivable,
  type DashboardWarranty,
} from '@/shared/services/dashboard-service';
import { dataColumns } from '@/shared/table/data-table';
import { PROJECT_STATUSES } from '@/shared/types/business';
import { DATA_SCOPE_LABELS } from '@/shared/types/permissions';
import { baseOption, categoryAxis, fullMoney, SERIES, TEXT_PRIMARY, valueAxis } from '@/shared/utils/chart-theme';
import { withBasePath } from '@/shared/utils/base-path';
import PendingApprovalsCard from './PendingApprovalsCard.vue';
import TargetPerformanceCard from './TargetPerformanceCard.vue';

const { me, can, canOption } = useMe();
const filters = reactive({ year: undefined as number | undefined, metric: 'accepted' as DashboardMetric, departmentId: undefined as string | undefined, ownerUserId: undefined as string | undefined });
const summary = useQuery({ queryKey: ['dashboard', filters], queryFn: () => getDashboardApi({ ...filters }), placeholderData: keepPreviousData });
const data = computed(() => summary.data.value);
const canApproveQuotes = computed(() => can('quotes', 'update') && canOption('quotes', 'approve'));
const canManageTargets = computed(() => can('company.settings', 'update'));

// 兩張清單各自分頁，部門、負責業務或帳齡篩選變動時回到第一頁。
const receivablePaging = reactive({ page: 1, pageSize: 10 });
const receivableAgingFilter = ref<AgingFilterKey | undefined>(undefined);
const warrantyPaging = reactive({ page: 1, pageSize: 10 });
watch(
  () => [filters.departmentId, filters.ownerUserId, receivableAgingFilter.value],
  () => {
    receivablePaging.page = 1;
  },
);
watch(
  () => [filters.departmentId, filters.ownerUserId],
  () => {
    warrantyPaging.page = 1;
  },
);
const listFilter = computed(() => ({ departmentId: filters.departmentId, ownerUserId: filters.ownerUserId }));
const receivables = useQuery({
  queryKey: ['dashboard-receivables', listFilter, receivableAgingFilter, receivablePaging],
  queryFn: () => listDashboardReceivablesApi({ ...listFilter.value, agingBucket: receivableAgingFilter.value, ...receivablePaging }),
  enabled: computed(() => !!data.value?.receivables),
  placeholderData: keepPreviousData,
});
const warranties = useQuery({
  queryKey: ['dashboard-warranties', listFilter, warrantyPaging],
  queryFn: () => listDashboardExpiringWarrantiesApi({ ...listFilter.value, ...warrantyPaging }),
  enabled: computed(() => !!data.value?.expiringWarranties),
  placeholderData: keepPreviousData,
});

const showAllStaff = computed(() => canOption('dashboard', 'view_all_staff'));
const canFilterDepartment = computed(() => ['company', 'department_tree'].includes(me.value?.scope.dataScope ?? ''));

// 「案件狀態」與「業務排行」卡片各自獨立的局部篩選；未設定時直接沿用上方全域篩選與 Summary 結果，零額外請求。
const statusDeptId = ref<string | undefined>(undefined);
const statusOwnerId = ref<string | undefined>(undefined);
const rankingDeptId = ref<string | undefined>(undefined);
const rankingOwnerId = ref<string | undefined>(undefined);

watch(
  () => [filters.departmentId, filters.ownerUserId],
  () => {
    statusDeptId.value = undefined;
    statusOwnerId.value = undefined;
    rankingDeptId.value = undefined;
    rankingOwnerId.value = undefined;
  },
);

const hasStatusLocalFilter = computed(() => statusDeptId.value !== undefined || statusOwnerId.value !== undefined);
const statusOverride = useQuery({
  queryKey: computed(() => ['dashboard-project-status', filters.year, statusDeptId.value ?? filters.departmentId, statusOwnerId.value ?? filters.ownerUserId]),
  queryFn: () =>
    getDashboardProjectStatusApi({
      year: filters.year,
      departmentId: statusDeptId.value ?? filters.departmentId,
      ownerUserId: statusOwnerId.value ?? filters.ownerUserId,
    }),
  enabled: computed(() => !!data.value && hasStatusLocalFilter.value),
  placeholderData: keepPreviousData,
});
const effectiveProjects = computed(() => (hasStatusLocalFilter.value && statusOverride.data.value ? statusOverride.data.value : data.value?.projects));

const hasRankingLocalFilter = computed(() => rankingDeptId.value !== undefined || rankingOwnerId.value !== undefined);
const rankingOverride = useQuery({
  queryKey: computed(() => ['dashboard-ranking', filters.year, filters.metric, rankingDeptId.value ?? filters.departmentId, rankingOwnerId.value ?? filters.ownerUserId]),
  queryFn: () =>
    getDashboardRankingApi({
      year: filters.year,
      metric: filters.metric,
      departmentId: rankingDeptId.value ?? filters.departmentId,
      ownerUserId: rankingOwnerId.value ?? filters.ownerUserId,
    }),
  enabled: computed(() => !!data.value && showAllStaff.value && hasRankingLocalFilter.value),
  placeholderData: keepPreviousData,
});
const effectiveRanking = computed(() => (hasRankingLocalFilter.value && rankingOverride.data.value ? rankingOverride.data.value.items : data.value?.ranking ?? []));
const departments = useQuery({ queryKey: ['directory-departments'], queryFn: listDirectoryDepartmentsApi, enabled: canFilterDepartment });
const departmentTree = computed(() => {
  const rows = departments.data.value ?? [];
  const build = (parentId: string | null): unknown[] => rows.filter((row) => row.parentId === parentId).map((row) => ({ value: row.id, title: row.name, children: build(row.id) }));
  return build(null);
});

const metricOptions = [
  { value: 'accepted', label: '報價接受' },
  { value: 'orders', label: '接單' },
  { value: 'invoiced', label: '開票' },
];
const metricLabel = computed(() => metricOptions.find((option) => option.value === (data.value?.metric ?? filters.metric))!.label);
const yearOptions = computed(() => {
  const current = data.value?.isCurrentYear ? data.value.fiscalYear : new Date().getFullYear();
  return [0, 1, 2, 3].map((offset) => ({ value: current - offset, label: `${current - offset} 年度` }));
});
const fiscalNote = computed(() => (data.value && data.value.fiscalYearStartMonth !== 1 ? `（會計年度自 ${data.value.fiscalYearStartMonth} 月起）` : ''));
const monthNames = computed(() => (data.value?.monthLabels ?? []).map((label) => `${Number(label.slice(5))}月`));
const showTable = ref(false);

// ---- 表格檢視與兩張清單：資料都是後端算好、排好的，這裡只負責顯示 ----
interface MonthRow {
  month: string;
  thisYear: number | null;
  lastYear: number | null;
}
type ReceivableRow = DashboardReceivable;
type WarrantyRow = DashboardWarranty;

const monthRows = computed<MonthRow[]>(() => monthNames.value.map((month, index) => ({ month, thisYear: data.value?.trend.thisYear[index] ?? null, lastYear: data.value?.trend.lastYear[index] ?? null })));
const monthCol = dataColumns<MonthRow>();
const monthColumns = computed(() => [
  monthCol.accessor('month', { header: '月份' }),
  monthCol.accessor('thisYear', { header: `${data.value?.fiscalYear} 年度`, meta: { align: 'right' } }),
  monthCol.accessor('lastYear', { header: `${(data.value?.fiscalYear ?? 0) - 1} 年度`, meta: { align: 'right' } }),
]);

const receivableCol = dataColumns<ReceivableRow>();
const receivableColumns = computed(() => [
  receivableCol.accessor('invoiceNo', { header: '發票', meta: { width: 120 } }),
  receivableCol.accessor('projectName', { header: '專案／客戶' }),
  receivableCol.accessor('dueDate', { header: '到期日', meta: { width: 110 } }),
  // 沒有檢視金額的權限時，後端不回傳金額，也不顯示這一欄。
  ...(data.value?.canViewAmount ? [receivableCol.accessor('outstanding', { header: '未收', meta: { width: 110, align: 'right' as const } })] : []),
]);

const warrantyCol = dataColumns<WarrantyRow>();
const warrantyColumns = [
  warrantyCol.accessor('subject', { header: '保固書名稱' }),
  warrantyCol.accessor('projectName', { header: '專案／客戶' }),
  warrantyCol.accessor('endDate', { header: '到期日', meta: { width: 110 } }),
];

/** 月趨勢：今年與去年兩條線，同一個 y 軸；hover 顯示十字線與兩年數字。 */
const trendOption = computed(() => {
  const d = data.value;
  if (!d) return {};
  // 今年只畫到目前月份，未來月份留空而不是畫成 0。
  const thisYear = d.trend.thisYear.map((value, index) => (d.currentMonthIndex !== null && index > d.currentMonthIndex ? null : value));
  const line = (name: string, values: (number | null)[], color: string) => ({
    name,
    type: 'line',
    data: values,
    smooth: false,
    showSymbol: true,
    symbol: 'circle',
    symbolSize: 8,
    lineStyle: { width: 2, color },
    itemStyle: { color, borderColor: '#fff', borderWidth: 2 },
    emphasis: { focus: 'series' },
    endLabel: { show: true, formatter: '{a}', color: TEXT_PRIMARY, fontSize: 12 },
  });
  return {
    ...baseOption,
    grid: { ...baseOption.grid, right: 72 },
    tooltip: { ...baseOption.tooltip, trigger: 'axis', axisPointer: { type: 'line' }, valueFormatter: (value: number | null) => fullMoney(value) },
    xAxis: { ...categoryAxis(monthNames.value), boundaryGap: false },
    yAxis: valueAxis,
    series: [line(`${d.fiscalYear} 年度`, thisYear, SERIES[0]), line(`${d.fiscalYear - 1} 年度`, d.trend.lastYear, SERIES[1])],
  };
});

/** 季度：今年與去年並排長條，若有設定業績目標則疊加目標虛線。 */
const quarterOption = computed(() => {
  const d = data.value;
  if (!d) return {};
  const bar = (name: string, values: (number | null)[], color: string) => ({
    name,
    type: 'bar',
    data: values,
    barMaxWidth: 28,
    barGap: '8%',
    itemStyle: { color, borderRadius: [4, 4, 0, 0], borderColor: '#fff', borderWidth: 1 },
  });
  const series: unknown[] = [bar(`${d.fiscalYear} 年度`, d.quarters.thisYear, SERIES[0]), bar(`${d.fiscalYear - 1} 年度`, d.quarters.lastYear, SERIES[1])];
  if (d.target && d.canViewAmount && d.target.quarterTargets.some((value) => (value ?? 0) > 0)) {
    series.push({
      name: '季度目標',
      type: 'line',
      data: d.target.quarterTargets,
      symbol: 'diamond',
      symbolSize: 8,
      lineStyle: { width: 2, type: 'dashed', color: '#fa8c16' },
      itemStyle: { color: '#fa8c16' },
    });
  }
  return {
    ...baseOption,
    tooltip: { ...baseOption.tooltip, trigger: 'axis', axisPointer: { type: 'shadow' }, valueFormatter: (value: number | null) => fullMoney(value) },
    xAxis: categoryAxis(['第 1 季', '第 2 季', '第 3 季', '第 4 季']),
    yAxis: valueAxis,
    series,
  };
});

const AGING_COLORS: Record<string, string> = {
  current: '#52c41a',
  d1_30: '#faad14',
  d31_60: '#fa8c16',
  d61_90: '#f5222d',
  d90_plus: '#a8071a',
};

/** 應收帳款 5 區間帳齡分布圖；點擊柱狀可切換篩選下方明細。 */
const agingOption = computed(() => {
  const buckets = data.value?.receivables?.aging ?? [];
  const canAmount = data.value?.canViewAmount ?? false;
  return {
    ...baseOption,
    legend: undefined,
    grid: { ...baseOption.grid, top: 10, left: 10, right: 16, bottom: 26 },
    tooltip: {
      ...baseOption.tooltip,
      trigger: 'axis',
      axisPointer: { type: 'shadow' },
      formatter: (items: { dataIndex: number }[]) => {
        const bucket = buckets[items[0]?.dataIndex ?? 0];
        if (!bucket) return '';
        return `${bucket.label}<br/>張數：${bucket.count} 張${canAmount ? `<br/>金額：${fullMoney(bucket.amount)}` : ''}`;
      },
    },
    xAxis: categoryAxis(buckets.map((bucket) => bucket.label)),
    yAxis: { ...valueAxis, axisLabel: canAmount ? valueAxis.axisLabel : { formatter: '{value} 張' } },
    series: [
      {
        type: 'bar',
        barMaxWidth: 34,
        cursor: 'pointer',
        data: buckets.map((bucket) => ({
          value: canAmount ? (bucket.amount ?? 0) : bucket.count,
          itemStyle: {
            color: AGING_COLORS[bucket.key] ?? SERIES[0],
            opacity: !receivableAgingFilter.value || receivableAgingFilter.value === bucket.key ? 1 : 0.35,
            borderRadius: [4, 4, 0, 0],
          },
        })),
      },
    ],
  };
});

function toggleAgingBucket(index: number) {
  const bucket = data.value?.receivables?.aging[index];
  if (!bucket) return;
  receivableAgingFilter.value = receivableAgingFilter.value === bucket.key ? undefined : bucket.key;
}

/** 橫向單色長條（案件狀態、業務排行）：一個數列不需要圖例，數值直接標在柱尾。 */
function horizontalBars(labels: string[], values: number[], formatter: (value: number) => string) {
  return {
    ...baseOption,
    legend: undefined,
    grid: { ...baseOption.grid, top: 8, right: 72 },
    tooltip: { ...baseOption.tooltip, trigger: 'item', valueFormatter: (value: number) => formatter(value) },
    xAxis: { ...valueAxis, axisLabel: { show: false }, splitLine: { show: false } },
    yAxis: { ...categoryAxis(labels), inverse: true, axisLine: { show: false } },
    series: [
      {
        type: 'bar',
        data: values,
        barMaxWidth: 18,
        itemStyle: { color: SERIES[0], borderRadius: [0, 4, 4, 0] },
        label: { show: true, position: 'right', color: TEXT_PRIMARY, formatter: ({ value }: { value: number }) => formatter(value) },
      },
    ],
  };
}

const statusOption = computed(() => {
  const counts = effectiveProjects.value?.statusCounts ?? {};
  const statuses = PROJECT_STATUSES.filter((status) => counts[status.value]);
  return horizontalBars(statuses.map((status) => status.label), statuses.map((status) => counts[status.value]), (value) => `${value} 件`);
});

const rankingOption = computed(() => {
  const ranking = effectiveRanking.value;
  return horizontalBars(ranking.map((row) => row.name), ranking.map((row) => row.amount ?? 0), fullMoney);
});

const growthText = computed(() => {
  const rate = data.value?.kpi.growthRate;
  if (rate === null || rate === undefined) return null;
  return `${rate >= 0 ? '▲' : '▼'} ${Math.abs(rate)}%`;
});
</script>

<template>
  <a-space direction="vertical" :size="16" style="width: 100%">
    <a-card :bordered="false" :body-style="{ padding: '12px 16px' }">
      <div class="filters">
        <a-space wrap>
          <a-select v-model:value="filters.year" :options="yearOptions" placeholder="本年度" allow-clear style="width: 120px" />
          <a-segmented v-if="data?.canViewAmount !== false" v-model:value="filters.metric" :options="metricOptions" />
          <a-tree-select
            v-if="canFilterDepartment"
            v-model:value="filters.departmentId"
            :tree-data="departmentTree"
            show-search
            tree-node-filter-prop="title"
            allow-clear
            tree-default-expand-all
            placeholder="全部部門"
            style="width: 180px"
          />
          <div v-if="showAllStaff" style="width: 180px"><UserSelect v-model:value="filters.ownerUserId" allow-clear placeholder="全部負責人" /></div>
        </a-space>
        <span class="scope">資料範圍：{{ DATA_SCOPE_LABELS[me?.scope.dataScope ?? 'own'] }} {{ fiscalNote }}</span>
      </div>
    </a-card>

    <a-alert
      v-if="summary.isError.value"
      type="error"
      show-icon
      message="無法載入戰情 Dashboard 資料"
      :description="(summary.error.value as Error)?.message || '請確認後端 API 已重啟並完成資料庫遷移。'"
    >
      <template #action>
        <a-button size="small" @click="summary.refetch()">重新載入</a-button>
      </template>
    </a-alert>
    <a-skeleton v-else-if="!data" active />
    <template v-else>
      <a-alert v-if="!data.canViewAmount" type="info" show-icon message="您沒有檢視金額的權限，以下只顯示案件數。" />

      <PendingApprovalsCard
        v-if="canApproveQuotes && (data.pendingApprovalsCount ?? 0) > 0"
        :department-id="filters.departmentId"
        :owner-user-id="filters.ownerUserId"
      />

      <div class="kpis">
        <template v-if="data.canViewAmount">
          <div class="kpi">
            <div class="kpi-label">{{ data.fiscalYear }} 年度{{ metricLabel }}（未稅）</div>
            <div class="kpi-value">{{ fullMoney(data.kpi.yearToDate) }}</div>
            <div class="kpi-sub">
              去年同期 {{ fullMoney(data.kpi.lastYearToDate) }}
              <span v-if="growthText" :class="(data.kpi.growthRate ?? 0) >= 0 ? 'up' : 'down'">{{ growthText }}</span>
            </div>
          </div>
          <div v-if="data.isCurrentYear" class="kpi">
            <div class="kpi-label">本季（第 {{ data.kpi.currentQuarterNo }} 季）</div>
            <div class="kpi-value">{{ fullMoney(data.kpi.currentQuarter) }}</div>
            <div class="kpi-sub">本月 {{ fullMoney(data.kpi.currentMonth) }}</div>
          </div>
        </template>
        <div v-if="data.target" class="kpi">
          <div class="kpi-label">年度目標達成（{{ data.target.scopeLabel }}）</div>
          <div class="kpi-value">{{ data.target.annualRate }}%</div>
          <a-progress
            :percent="Math.min(100, data.target.annualRate)"
            :show-info="false"
            size="small"
            :stroke-color="data.target.annualRate >= 100 ? '#52c41a' : '#1677ff'"
            style="margin-bottom: 4px"
          />
          <div class="kpi-sub">
            <template v-if="data.canViewAmount">目標 {{ fullMoney(data.target.annualTarget) }} · 尚差 {{ fullMoney(data.target.annualGap) }}</template>
            <template v-if="data.target.currentQuarterRate !== null"> · 本季 {{ data.target.currentQuarterRate }}%</template>
            <template v-if="data.target.projectedRate !== null"> · 預估年底 {{ data.target.projectedRate }}%</template>
          </div>
        </div>
        <div v-else-if="canManageTargets" class="kpi">
          <div class="kpi-label">年度業績目標</div>
          <div class="kpi-value" style="font-size: 16px; color: #8c8c8c">尚未設定</div>
          <div class="kpi-sub"><a :href="withBasePath('/admin/settings?tab=targets')">前往設定年度／季度目標</a></div>
        </div>
        <div class="kpi">
          <div class="kpi-label">進行中案件</div>
          <div class="kpi-value">{{ data.projects.active }}</div>
          <div class="kpi-sub">本年度新增 {{ data.projects.createdThisYear }} 件</div>
        </div>
        <div class="kpi">
          <div class="kpi-label">成交率（本年度）</div>
          <div class="kpi-value">{{ data.projects.winRate === null ? '—' : `${data.projects.winRate}%` }}</div>
          <div class="kpi-sub">成交 {{ data.projects.won }} ／ 未成案 {{ data.projects.lost }}</div>
        </div>
        <div v-if="data.receivables" class="kpi">
          <div class="kpi-label">應收未收</div>
          <div class="kpi-value">{{ data.canViewAmount ? fullMoney(data.receivables.outstanding) : `${data.receivables.count} 張` }}</div>
          <div class="kpi-sub">
            <span v-if="data.receivables.overdueCount" class="down">逾期 {{ data.receivables.overdueCount }} 張{{ data.canViewAmount ? ` · ${fullMoney(data.receivables.overdue)}` : '' }}</span>
            <span v-else>沒有逾期</span>
          </div>
        </div>
        <div v-if="canApproveQuotes && data.pendingApprovalsCount === 0" class="kpi">
          <div class="kpi-label">待核准報價</div>
          <div class="kpi-value">0</div>
          <div class="kpi-sub">所有送審報價皆已處理</div>
        </div>
      </div>

      <a-row v-if="data.canViewAmount" :gutter="[16, 16]">
        <a-col :xs="24" :xl="16">
          <a-card :bordered="false" :title="`每月${metricLabel}（未稅）`">
            <template #extra><a-switch v-model:checked="showTable" checked-children="表格" un-checked-children="圖表" /></template>
            <EChart v-if="!showTable" :option="trendOption" :height="300" :label="`每月${metricLabel}，今年與去年比較`" />
            <DataTable v-else :data="monthRows" :columns="monthColumns" row-key="month" size="small" :scroll-x="480">
              <template #cell="{ columnId, record }">
                <template v-if="columnId === 'thisYear' || columnId === 'lastYear'">{{ fullMoney(record[columnId]) }}</template>
              </template>
            </DataTable>
          </a-card>
        </a-col>
        <a-col :xs="24" :xl="8">
          <a-card :bordered="false" title="季度比較">
            <EChart :option="quarterOption" :height="300" label="各季業績，今年與去年比較" />
          </a-card>
        </a-col>
      </a-row>

      <TargetPerformanceCard
        :year="filters.year"
        :metric="filters.metric"
        :metric-label="metricLabel"
        :department-id="filters.departmentId"
        :owner-user-id="filters.ownerUserId"
        :department-tree="departmentTree"
        :can-filter-department="canFilterDepartment"
        :can-manage-targets="canManageTargets"
      />

      <a-row :gutter="[16, 16]">
        <a-col :xs="24" :lg="data.ranking && data.canViewAmount ? 12 : 24">
          <a-card :bordered="false" title="案件狀態">
            <template v-if="canFilterDepartment || showAllStaff" #extra>
              <a-space wrap :size="6">
                <a-tree-select
                  v-if="canFilterDepartment"
                  v-model:value="statusDeptId"
                  :tree-data="departmentTree"
                  show-search
                  tree-node-filter-prop="title"
                  allow-clear
                  tree-default-expand-all
                  size="small"
                  placeholder="選擇或搜尋部門"
                  style="width: 150px"
                />
                <div v-if="showAllStaff" style="width: 160px">
                  <UserSelect v-model:value="statusOwnerId" allow-clear size="small" placeholder="選擇或搜尋業務" />
                </div>
              </a-space>
            </template>
            <a-spin :spinning="statusOverride.isFetching.value">
              <EChart v-if="Object.keys(effectiveProjects?.statusCounts ?? {}).length" :option="statusOption" :height="240" label="各狀態案件數" />
              <a-empty v-else description="沒有符合條件的專案" />
            </a-spin>
          </a-card>
        </a-col>
        <a-col v-if="data.ranking && data.canViewAmount" :xs="24" :lg="12">
          <a-card :bordered="false" :title="`業務排行（${metricLabel}）`">
            <template v-if="canFilterDepartment || showAllStaff" #extra>
              <a-space wrap :size="6">
                <a-tree-select
                  v-if="canFilterDepartment"
                  v-model:value="rankingDeptId"
                  :tree-data="departmentTree"
                  show-search
                  tree-node-filter-prop="title"
                  allow-clear
                  tree-default-expand-all
                  size="small"
                  placeholder="選擇或搜尋部門"
                  style="width: 150px"
                />
                <div v-if="showAllStaff" style="width: 160px">
                  <UserSelect v-model:value="rankingOwnerId" allow-clear size="small" placeholder="選擇或搜尋業務" />
                </div>
              </a-space>
            </template>
            <a-spin :spinning="rankingOverride.isFetching.value">
              <EChart v-if="effectiveRanking.length" :option="rankingOption" :height="240" label="各負責人業績排行" />
              <a-empty v-else description="本年度沒有業績" />
            </a-spin>
          </a-card>
        </a-col>
      </a-row>

      <a-row :gutter="[16, 16]">
        <a-col v-if="data.receivables" :xs="24" :xl="14">
          <a-card :bordered="false" :title="`應收帳款與帳齡分析（${data.receivables.count} 張）`">
            <template #extra>
              <a-space wrap :size="4">
                <a-tag :color="!receivableAgingFilter ? 'blue' : undefined" class="clickable-tag" @click="receivableAgingFilter = undefined">全部</a-tag>
                <a-tag :color="receivableAgingFilter === 'overdue' ? 'red' : undefined" class="clickable-tag" @click="receivableAgingFilter = receivableAgingFilter === 'overdue' ? undefined : 'overdue'">
                  全部逾期（{{ data.receivables.overdueCount }}）
                </a-tag>
                <a-tag
                  v-for="bucket in data.receivables.aging ?? []"
                  :key="bucket.key"
                  :color="receivableAgingFilter === bucket.key ? 'processing' : undefined"
                  class="clickable-tag"
                  @click="receivableAgingFilter = receivableAgingFilter === bucket.key ? undefined : bucket.key"
                >
                  {{ bucket.label }}（{{ bucket.count }}）
                </a-tag>
              </a-space>
            </template>

            <a-row v-if="data.receivables.count > 0 && (data.receivables.aging?.length ?? 0) > 0" :gutter="[16, 12]" style="margin-bottom: 12px">
              <a-col :xs="24" :md="14">
                <EChart :option="agingOption" :height="190" label="應收帳款帳齡分布，點擊長條可篩選發票" @select="({ dataIndex }) => toggleAgingBucket(dataIndex)" />
              </a-col>
              <a-col :xs="24" :md="10">
                <div class="risk-box">
                  <div class="risk-title">逾期高風險客戶 Top 5</div>
                  <div v-if="(data.receivables.topOverdueClients?.length ?? 0) > 0" class="risk-list">
                    <div v-for="client in data.receivables.topOverdueClients ?? []" :key="client.clientId" class="risk-row">
                      <div class="risk-name">
                        <span>{{ client.clientName }}</span>
                        <span class="muted">{{ client.overdueCount }} 張 · 最長 {{ client.maxOverdueDays }} 天</span>
                      </div>
                      <strong v-if="data.canViewAmount" class="down">{{ fullMoney(client.overdueAmount) }}</strong>
                    </div>
                  </div>
                  <div v-else class="muted" style="padding: 16px 0; text-align: center">目前沒有逾期客戶</div>
                </div>
              </a-col>
            </a-row>

            <DataTable
              :data="receivables.data.value?.items ?? []"
              :columns="receivableColumns"
              row-key="id"
              size="small"
              :scroll-x="520"
              :loading="receivables.isFetching.value"
              :pagination="{ page: receivablePaging.page, pageSize: receivablePaging.pageSize, total: receivables.data.value?.total ?? 0 }"
              @change="(state) => Object.assign(receivablePaging, { page: state.page, pageSize: state.pageSize })"
            >
              <template #cell="{ columnId, record }">
                <template v-if="columnId === 'projectName'">
                  <a :href="withBasePath(`/projects/detail?id=${record.projectId}`)">{{ record.projectName }}</a>
                  <div class="muted">{{ record.clientName }}</div>
                </template>
                <template v-else-if="columnId === 'dueDate'">
                  {{ record.dueDate ?? '—' }}
                  <a-tag v-if="record.isOverdue" :color="(record.overdueDays ?? 0) > 60 ? 'error' : 'warning'" style="margin-left: 4px">
                    {{ record.overdueDays ? `逾期 ${record.overdueDays} 天` : '已逾期' }}
                  </a-tag>
                </template>
                <template v-else-if="columnId === 'outstanding'">{{ fullMoney(record.outstanding) }}</template>
              </template>
              <template #empty><a-empty description="沒有符合條件的未收款發票" /></template>
            </DataTable>
          </a-card>
        </a-col>
        <a-col v-if="data.expiringWarranties" :xs="24" :xl="10">
          <a-card :bordered="false" :title="`90 天內到期的保固（${data.expiringWarranties.count} 件）`">
            <DataTable
              :data="warranties.data.value?.items ?? []"
              :columns="warrantyColumns"
              row-key="id"
              size="small"
              :scroll-x="480"
              :loading="warranties.isFetching.value"
              :pagination="{ page: warrantyPaging.page, pageSize: warrantyPaging.pageSize, total: warranties.data.value?.total ?? 0 }"
              @change="(state) => Object.assign(warrantyPaging, { page: state.page, pageSize: state.pageSize })"
            >
              <template #cell="{ columnId, record }">
                <template v-if="columnId === 'subject'">{{ record.subject }}<div class="muted">{{ record.warrantyNo }}</div></template>
                <template v-else-if="columnId === 'projectName'">
                  <a :href="withBasePath(`/projects/detail?id=${record.projectId}`)">{{ record.projectName }}</a>
                  <div class="muted">{{ record.clientName }}</div>
                </template>
              </template>
              <template #empty><a-empty description="近期沒有到期的保固" /></template>
            </DataTable>
          </a-card>
        </a-col>
      </a-row>
    </template>
  </a-space>
</template>

<style scoped>
.filters {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}
.scope {
  color: #888;
  font-size: 13px;
}
.kpis {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(200px, 1fr));
  gap: 16px;
}
.kpi {
  background: #fff;
  border-radius: 8px;
  padding: 16px 20px;
}
.kpi-label {
  color: #595959;
  font-size: 13px;
}
.kpi-value {
  margin: 6px 0 4px;
  font-size: 26px;
  font-weight: 600;
  color: #1f1f1f;
  font-variant-numeric: tabular-nums;
}
.kpi-sub {
  color: #8c8c8c;
  font-size: 12px;
}
.up {
  color: #237804;
  margin-left: 6px;
}
.down {
  color: #cf1322;
  margin-left: 6px;
}
.muted {
  color: #999;
  font-size: 12px;
}
.clickable-tag {
  cursor: pointer;
  user-select: none;
}
.risk-box {
  background: #fafafa;
  border: 1px solid #f0f0f0;
  border-radius: 6px;
  padding: 10px 12px;
  height: 100%;
}
.risk-title {
  font-size: 13px;
  font-weight: 600;
  color: #262626;
  margin-bottom: 8px;
}
.risk-list {
  display: flex;
  flex-direction: column;
  gap: 6px;
}
.risk-row {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
  font-size: 12px;
}
.risk-name {
  display: flex;
  flex-direction: column;
  min-width: 0;
}
</style>
