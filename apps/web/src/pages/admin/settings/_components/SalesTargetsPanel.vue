<script setup lang="ts">
/**
 * @component SalesTargetsPanel
 * 業績目標設定面板（公司參數頁分頁）：維護全公司、各部門與各業務之會計年度 Q1～Q4 未稅業績目標，自動加總年度目標。
 */
import { computed, reactive, ref, watch } from 'vue';
import { message, theme } from 'ant-design-vue';
import { useQuery, useQueryClient } from '@tanstack/vue-query';
import DataTable from '@/app/components/DataTable.vue';
import { dataColumns } from '@/shared/table/data-table';
import {
  DASHBOARD_METRICS,
  getSalesTargetsApi,
  saveSalesTargetsApi,
  type DashboardMetric,
  type SalesTargetRowInput,
} from '@/shared/services/dashboard-service';
import { fullMoney } from '@/shared/utils/chart-theme';

const props = defineProps<{ editable: boolean }>();

const queryClient = useQueryClient();
const currentYear = new Date().getFullYear();
const year = ref<number>(currentYear);
const metric = ref<DashboardMetric>(DASHBOARD_METRICS[0].value);
const saving = ref(false);

// 選中的指標用系統主色標示，比預設的白底更醒目。
const { token } = theme.useToken();
const segmentedVars = computed(() => ({ '--seg-primary': token.value.colorPrimary }));

const yearOptions = [-1, 0, 1, 2].map((offset) => ({ value: currentYear + offset, label: `${currentYear + offset} 年度` }));
const metricOptions = DASHBOARD_METRICS;

const query = useQuery({
  queryKey: ['sales-targets', year, metric],
  queryFn: () => getSalesTargetsApi({ year: year.value, metric: metric.value }),
});

interface EditableTargetRow {
  rowKey: string;
  scopeType: 'company' | 'department' | 'user';
  targetId: string | null;
  label: string;
  subtitle?: string | null;
  q1: number;
  q2: number;
  q3: number;
  q4: number;
}

const companyRow = reactive<EditableTargetRow>({ rowKey: 'company', scopeType: 'company', targetId: null, label: '全公司', q1: 0, q2: 0, q3: 0, q4: 0 });
const departmentRows = ref<EditableTargetRow[]>([]);
const userRows = ref<EditableTargetRow[]>([]);

watch(
  () => query.data.value,
  (value) => {
    if (!value) return;
    Object.assign(companyRow, { q1: value.company.q1, q2: value.company.q2, q3: value.company.q3, q4: value.company.q4 });
    const deptById = new Map(value.departments.map((dept) => [dept.targetId, dept]));
    const depth = (parentId: string | null): number => (parentId && deptById.has(parentId) ? depth(deptById.get(parentId)!.parentId) + 1 : 0);
    // 後端的 SortOrder 是「同層」順序，平鋪排序會讓各部門的下層交錯；這裡依樹狀展開（上層後緊接自己的下層），與部門頁一致。
    // 上層部門停用（不在清單內）時，該部門當作最上層。
    const childrenOf = (parentId: string | null) =>
      value.departments.filter((dept) => (dept.parentId && deptById.has(dept.parentId) ? dept.parentId : null) === parentId);
    const ordered: typeof value.departments = [];
    const walk = (parentId: string | null) =>
      childrenOf(parentId).forEach((dept) => {
        ordered.push(dept);
        walk(dept.targetId);
      });
    walk(null);
    departmentRows.value = ordered.map((dept) => ({
      rowKey: `department:${dept.targetId}`,
      scopeType: 'department',
      targetId: dept.targetId,
      label: `${'　'.repeat(depth(dept.parentId))}${dept.name}`,
      q1: dept.q1,
      q2: dept.q2,
      q3: dept.q3,
      q4: dept.q4,
    }));
    userRows.value = value.users.map((user) => ({
      rowKey: `user:${user.targetId}`,
      scopeType: 'user',
      targetId: user.targetId,
      label: user.name,
      subtitle: user.departmentName,
      q1: user.q1,
      q2: user.q2,
      q3: user.q3,
      q4: user.q4,
    }));
  },
  { immediate: true },
);

const annualOf = (row: Pick<EditableTargetRow, 'q1' | 'q2' | 'q3' | 'q4'>) =>
  (Number(row.q1) || 0) + (Number(row.q2) || 0) + (Number(row.q3) || 0) + (Number(row.q4) || 0);

const col = dataColumns<EditableTargetRow>();
const columns = computed(() => [
  col.accessor('label', { header: '對象', meta: { width: 220 } }),
  col.accessor('q1', { header: '第 1 季', meta: { width: 140, align: 'right' } }),
  col.accessor('q2', { header: '第 2 季', meta: { width: 140, align: 'right' } }),
  col.accessor('q3', { header: '第 3 季', meta: { width: 140, align: 'right' } }),
  col.accessor('q4', { header: '第 4 季', meta: { width: 140, align: 'right' } }),
  col.display({ id: 'annual', header: '年度合計（未稅）', meta: { width: 150, align: 'right' } }),
]);

const companyRows = computed(() => [companyRow]);

async function save() {
  saving.value = true;
  try {
    const all = [companyRow, ...departmentRows.value, ...userRows.value];
    const items: SalesTargetRowInput[] = all.map((row) => ({
      scopeType: row.scopeType,
      targetId: row.targetId,
      q1: Number(row.q1) || 0,
      q2: Number(row.q2) || 0,
      q3: Number(row.q3) || 0,
      q4: Number(row.q4) || 0,
    }));
    await saveSalesTargetsApi({ fiscalYear: year.value, metric: metric.value, items });
    message.success('業績目標已儲存');
    queryClient.invalidateQueries({ queryKey: ['sales-targets'] });
    queryClient.invalidateQueries({ queryKey: ['dashboard'] });
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <a-space direction="vertical" :size="16" style="width: 100%">
    <a-card :bordered="false" :body-style="{ padding: '12px 16px' }">
      <div class="toolbar">
        <a-space wrap>
          <a-select v-model:value="year" :options="yearOptions" style="width: 130px" />
          <a-segmented v-model:value="metric" :options="metricOptions" class="metric-switch" :style="segmentedVars" />
          <span class="hint">
            金額以未稅為準；四季填 0 表示不設目標。會計年度自 {{ query.data.value?.fiscalYearStartMonth ?? 1 }} 月起算。
          </span>
        </a-space>
        <a-button v-if="props.editable" type="primary" :loading="saving" @click="save">儲存業績目標</a-button>
      </div>
    </a-card>

    <a-card :bordered="false" title="全公司目標" :loading="query.isLoading.value">
      <DataTable :data="companyRows" :columns="columns" row-key="rowKey" size="small" :scroll-x="880">
        <template #cell="{ columnId, record }">
          <template v-if="columnId === 'q1' || columnId === 'q2' || columnId === 'q3' || columnId === 'q4'">
            <a-input-number v-model:value="record[columnId]" :min="0" :precision="0" :disabled="!props.editable" style="width: 120px" />
          </template>
          <template v-else-if="columnId === 'annual'">
            <strong>{{ fullMoney(annualOf(record)) }}</strong>
          </template>
        </template>
      </DataTable>
    </a-card>

    <a-card :bordered="false" title="各部門目標" :loading="query.isLoading.value">
      <DataTable :data="departmentRows" :columns="columns" row-key="rowKey" size="small" :scroll-x="880">
        <template #cell="{ columnId, record }">
          <template v-if="columnId === 'q1' || columnId === 'q2' || columnId === 'q3' || columnId === 'q4'">
            <a-input-number v-model:value="record[columnId]" :min="0" :precision="0" :disabled="!props.editable" style="width: 120px" />
          </template>
          <template v-else-if="columnId === 'annual'">
            <strong>{{ fullMoney(annualOf(record)) }}</strong>
          </template>
        </template>
        <template #empty><a-empty description="尚無啟用中的部門" /></template>
      </DataTable>
    </a-card>

    <a-card :bordered="false" title="各業務個人目標" :loading="query.isLoading.value">
      <DataTable :data="userRows" :columns="columns" row-key="rowKey" size="small" :scroll-x="880">
        <template #cell="{ columnId, record }">
          <template v-if="columnId === 'label'">
            <div>{{ record.label }}</div>
            <div v-if="record.subtitle" class="hint">{{ record.subtitle }}</div>
          </template>
          <template v-else-if="columnId === 'q1' || columnId === 'q2' || columnId === 'q3' || columnId === 'q4'">
            <a-input-number v-model:value="record[columnId]" :min="0" :precision="0" :disabled="!props.editable" style="width: 120px" />
          </template>
          <template v-else-if="columnId === 'annual'">
            <strong>{{ fullMoney(annualOf(record)) }}</strong>
          </template>
        </template>
        <template #empty><a-empty description="尚無啟用中的成員" /></template>
      </DataTable>
    </a-card>
  </a-space>
</template>

<style scoped>
.toolbar {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}
.hint {
  color: #8c8c8c;
  font-size: 12px;
}
.metric-switch :deep(.ant-segmented-item-selected),
.metric-switch :deep(.ant-segmented-thumb) {
  background: var(--seg-primary);
  color: #fff;
}
</style>
