<script setup lang="ts">
/**
 * @component TargetPerformanceCard
 * 首頁「部門與個人業績目標達成總覽」卡片：
 * - 提供可模糊搜尋的部門樹下拉選單與遠端搜尋業務人員下拉選單，可依部門或依個人獨立篩選檢視
 * - 由後端計算目標、實績、達成率、尚差金額與本季達成率（含後端排序與分頁）
 */
import { computed, reactive, ref, watch } from 'vue';
import { keepPreviousData, useQuery } from '@tanstack/vue-query';
import DataTable, { type TableChange } from '@/app/components/DataTable.vue';
import UserSelect from '@/app/components/UserSelect.vue';
import { useMe } from '@/app/composables/use-me';
import {
  listDashboardTargetPerformanceApi,
  type DashboardMetric,
  type TargetPerformanceDimension,
  type TargetPerformanceRow,
} from '@/shared/services/dashboard-service';
import { dataColumns, paramsToSorting } from '@/shared/table/data-table';
import { fullMoney } from '@/shared/utils/chart-theme';
import { withBasePath } from '@/shared/utils/base-path';

const props = defineProps<{
  year?: number;
  metric: DashboardMetric;
  metricLabel: string;
  departmentId?: string;
  ownerUserId?: string;
  departmentTree: unknown[];
  canFilterDepartment: boolean;
  canManageTargets: boolean;
}>();

const { me, canOption } = useMe();
const canViewDepartments = computed(() => ['company', 'department_tree', 'department'].includes(me.value?.scope.dataScope ?? ''));
const canViewAllStaff = computed(() => canOption('dashboard', 'view_all_staff') && me.value?.scope.dataScope !== 'own');

const dimension = ref<TargetPerformanceDimension>(canViewDepartments.value ? 'department' : 'user');
const localDepartmentId = ref<string | undefined>(undefined);
const localOwnerUserId = ref<string | undefined>(undefined);

const query = reactive({
  sort: null as string | null,
  desc: true,
  page: 1,
  pageSize: 10,
});

// 全域篩選變動時清除卡片局部覆寫，避免兩個篩選條件重疊造成混淆。
watch(
  () => [props.departmentId, props.ownerUserId],
  () => {
    localDepartmentId.value = undefined;
    localOwnerUserId.value = undefined;
  },
);

const effectiveDepartmentId = computed(() => (dimension.value === 'department' ? localDepartmentId.value ?? props.departmentId : props.departmentId));
const effectiveOwnerUserId = computed(() => (dimension.value === 'user' ? localOwnerUserId.value ?? props.ownerUserId : props.ownerUserId));

watch(
  () => [props.year, props.metric, effectiveDepartmentId.value, effectiveOwnerUserId.value, dimension.value],
  () => {
    query.page = 1;
  },
);

const performance = useQuery({
  queryKey: computed(() => [
    'dashboard-target-performance',
    dimension.value,
    props.year,
    props.metric,
    effectiveDepartmentId.value,
    effectiveOwnerUserId.value,
    query.sort,
    query.desc,
    query.page,
    query.pageSize,
  ]),
  queryFn: () =>
    listDashboardTargetPerformanceApi({
      dimension: dimension.value,
      year: props.year,
      metric: props.metric,
      departmentId: effectiveDepartmentId.value,
      ownerUserId: effectiveOwnerUserId.value,
      sort: query.sort,
      desc: query.desc,
      page: query.page,
      pageSize: query.pageSize,
    }),
  placeholderData: keepPreviousData,
});

const data = computed(() => performance.data.value);
const sorting = computed(() => paramsToSorting(query.sort, query.desc, 'annualRate'));

const dimensionOptions = computed(() => {
  const opts: { value: TargetPerformanceDimension; label: string }[] = [];
  if (canViewDepartments.value) opts.push({ value: 'department', label: '依部門' });
  opts.push({ value: 'user', label: canViewAllStaff.value ? '依個人業務' : '我的績效' });
  return opts;
});

function onTableChange(change: TableChange) {
  query.page = change.page;
  query.pageSize = change.pageSize;
  query.sort = change.sort;
  query.desc = change.desc;
}

function rateColor(rate: number | null): string {
  if (rate === null) return '#d9d9d9';
  if (rate >= 100) return '#52c41a';
  if (rate >= 70) return '#1677ff';
  if (rate >= 40) return '#faad14';
  return '#ff4d4f';
}

const col = dataColumns<TargetPerformanceRow>();
const columns = computed(() => {
  const showMoney = data.value?.canViewAmount ?? true;
  const isCurrentYear = data.value?.isCurrentYear ?? true;
  const quarterTitle = data.value?.currentQuarterNo ? `本季（Q${data.value.currentQuarterNo}）` : '本季達成';
  return [
    col.accessor('name', { header: dimension.value === 'department' ? '部門' : '業務人員', enableSorting: true, meta: { width: 170 } }),
    ...(showMoney
      ? [
          col.accessor('annualTarget', { header: '年度目標', enableSorting: true, meta: { width: 125, align: 'right' as const } }),
          col.accessor('annualActual', { header: '年度實績', enableSorting: true, meta: { width: 125, align: 'right' as const } }),
        ]
      : []),
    col.accessor('annualRate', { header: '年度達成率', enableSorting: true, meta: { width: 195 } }),
    ...(showMoney ? [col.accessor('annualGap', { header: '尚差金額', meta: { width: 125, align: 'right' as const } })] : []),
    ...(isCurrentYear ? [col.accessor('currentQuarterRate', { header: quarterTitle, enableSorting: true, meta: { width: 175 } })] : []),
    col.accessor('count', { header: '件數', enableSorting: true, meta: { width: 80, align: 'right' as const } }),
  ];
});
</script>

<template>
  <a-card :bordered="false">
    <template #title>
      <div class="card-title-row">
        <span>部門與個人目標達成總覽（{{ metricLabel }}）</span>
        <a-tag class="app-display-tag" v-if="data && data.withTargetCount > 0" color="blue">
          已設目標 {{ data.withTargetCount }} ／ 已達標 {{ data.achievedCount }}
        </a-tag>
      </div>
    </template>
    <template #extra>
      <a-space wrap :size="8">
        <a-tree-select
          v-if="dimension === 'department' && canFilterDepartment"
          v-model:value="localDepartmentId"
          :tree-data="departmentTree"
          show-search
          tree-node-filter-prop="title"
          allow-clear
          tree-default-expand-all
          size="small"
          placeholder="選擇或搜尋部門"
          style="width: 185px"
        />
        <div v-else-if="dimension === 'user' && canViewAllStaff" style="width: 185px">
          <UserSelect v-model:value="localOwnerUserId" allow-clear size="small" placeholder="選擇或搜尋業務" />
        </div>
        <a-segmented v-if="dimensionOptions.length > 1" v-model:value="dimension" :options="dimensionOptions" size="small" />
        <a-button v-if="canManageTargets" size="small" :href="withBasePath('/admin/settings?tab=targets')">設定目標</a-button>
      </a-space>
    </template>

    <a-alert
      v-if="performance.isError.value"
      type="error"
      show-icon
      :message="(performance.error.value as Error)?.message || '無法載入業績目標達成總覽'"
    />

    <DataTable
      v-else
      :data="data?.items ?? []"
      :columns="columns"
      row-key="targetId"
      size="small"
      :loading="performance.isFetching.value"
      :sorting="sorting"
      :scroll-x="880"
      :pagination="{
        page: data?.page ?? query.page,
        pageSize: data?.pageSize ?? query.pageSize,
        total: data?.total ?? 0,
        showSizeChanger: true,
        showTotal: (total) => `共 ${total} 筆`,
      }"
      empty-text="沒有符合條件的部門或成員資料"
      @change="onTableChange"
    >
      <template #cell="{ columnId, record }">
        <template v-if="columnId === 'name'">
          <div class="name-main">{{ record.name }}</div>
          <div v-if="record.departmentName || record.account" class="muted">
            {{ [record.departmentName, record.account].filter(Boolean).join(' · ') }}
          </div>
        </template>

        <template v-else-if="columnId === 'annualTarget'">
          <span v-if="record.annualTarget !== null">{{ fullMoney(record.annualTarget) }}</span>
          <span v-else class="muted">—</span>
        </template>

        <template v-else-if="columnId === 'annualActual'">
          <strong>{{ fullMoney(record.annualActual) }}</strong>
        </template>

        <template v-else-if="columnId === 'annualRate'">
          <div v-if="record.annualRate !== null" class="rate-cell">
            <div class="rate-top">
              <strong :style="{ color: rateColor(record.annualRate) }">{{ record.annualRate.toFixed(1) }}%</strong>
              <span v-if="record.projectedRate !== null" class="muted">預估年底 {{ record.projectedRate.toFixed(0) }}%</span>
            </div>
            <a-progress
              :percent="Math.min(100, record.annualRate)"
              :show-info="false"
              :stroke-color="rateColor(record.annualRate)"
              size="small"
            />
          </div>
          <a-tag class="app-display-tag" v-else color="default">未設目標</a-tag>
        </template>

        <template v-else-if="columnId === 'annualGap'">
          <span v-if="record.annualGap === null" class="muted">—</span>
          <span v-else-if="record.annualGap <= 0" class="achieved">已達標</span>
          <span v-else>{{ fullMoney(record.annualGap) }}</span>
        </template>

        <template v-else-if="columnId === 'currentQuarterRate'">
          <template v-if="record.currentQuarterRate !== null">
            <strong :style="{ color: rateColor(record.currentQuarterRate) }">{{ record.currentQuarterRate.toFixed(1) }}%</strong>
            <div v-if="data?.canViewAmount" class="muted">
              {{ fullMoney(record.currentQuarterActual) }} / {{ fullMoney(record.currentQuarterTarget) }}
            </div>
          </template>
          <span v-else class="muted">
            {{ data?.canViewAmount && record.currentQuarterActual ? fullMoney(record.currentQuarterActual) : '—' }}
          </span>
        </template>

        <template v-else-if="columnId === 'count'">
          {{ record.count }} 件
        </template>
      </template>
    </DataTable>
  </a-card>
</template>

<style scoped>
.card-title-row {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}
.name-main {
  font-weight: 600;
  color: #1f1f1f;
}
.muted {
  font-size: 12px;
  color: #8c8c8c;
}
.rate-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
}
.rate-top {
  display: flex;
  justify-content: space-between;
  align-items: baseline;
  gap: 6px;
}
.achieved {
  color: #389e0d;
  font-weight: 600;
}
</style>
