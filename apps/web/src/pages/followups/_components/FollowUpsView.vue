<script setup lang="ts">
/**
 * @component FollowUpsView
 * 跨專案跟進紀錄總表：列出目前資料範圍內所有專案的紀錄，主管可一次看完部屬的跟進。
 * 篩選（含待處理／已完成）、排序、分頁全部送給 API；這頁只讀，修改與標示完成請點專案連到該專案的「跟進紀錄」頁籤。
 */
import { computed, reactive, ref } from 'vue';
import dayjs, { type Dayjs } from 'dayjs';
import { keepPreviousData, useQuery } from '@tanstack/vue-query';
import DataTable, { type TableChange } from '@/app/components/DataTable.vue';
import UserSelect from '@/app/components/UserSelect.vue';
import { useMe } from '@/app/composables/use-me';
import { listDirectoryDepartmentsApi } from '@/shared/services/business-service';
import {
  FOLLOW_UP_STATUSES,
  FOLLOW_UP_TYPES,
  followUpDue,
  followUpWhen,
  followUpTypeLabel,
  listFollowUpsApi,
  type FollowUpRow,
  type FollowUpSearchQuery,
  type FollowUpStatus,
} from '@/shared/services/followup-service';
import { dataColumns, type SortingState } from '@/shared/table/data-table';
import { DATA_SCOPE_LABELS } from '@/shared/types/permissions';
import { withBasePath } from '@/shared/utils/base-path';

const { me } = useMe();
const filters = reactive({
  keyword: '',
  type: undefined as string | undefined,
  status: undefined as FollowUpStatus | undefined,
  createdBy: undefined as string | undefined,
  departmentId: undefined as string | undefined,
  range: [] as Dayjs[],
});
const keywordInput = ref('');
const paging = reactive({ page: 1, pageSize: 20, sort: 'createdAt' as 'createdAt' | 'nextFollowUpOn', desc: true });

const query = computed<FollowUpSearchQuery>(() => ({
  keyword: filters.keyword || undefined,
  type: filters.type,
  status: filters.status,
  createdBy: filters.createdBy,
  departmentId: filters.departmentId,
  from: filters.range[0]?.format('YYYY-MM-DD'),
  to: filters.range[1]?.format('YYYY-MM-DD'),
  ...paging,
}));
const list = useQuery({ queryKey: ['followups-all', query], queryFn: () => listFollowUpsApi(query.value), placeholderData: keepPreviousData });

// 只有部門樹與全公司範圍才有其他部門可選；部門樹是已完整載入的小型樹狀結構，前端只組裝顯示。
const canFilterDepartment = computed(() => ['company', 'department_tree'].includes(me.value?.scope.dataScope ?? ''));
const departments = useQuery({ queryKey: ['directory-departments'], queryFn: listDirectoryDepartmentsApi, enabled: canFilterDepartment });
const departmentTree = computed(() => {
  const rows = departments.data.value ?? [];
  const build = (parentId: string | null): unknown[] => rows.filter((row) => row.parentId === parentId).map((row) => ({ value: row.id, title: row.name, children: build(row.id) }));
  return build(null);
});

function onFilterChange() {
  paging.page = 1;
}

function search() {
  filters.keyword = keywordInput.value.trim();
  onFilterChange();
}

function reset() {
  keywordInput.value = '';
  Object.assign(filters, { keyword: '', type: undefined, status: undefined, createdBy: undefined, departmentId: undefined, range: [] });
  onFilterChange();
}

function onTableChange(change: TableChange) {
  paging.page = change.page;
  paging.pageSize = change.pageSize;
  paging.sort = change.sort === 'nextFollowUpOn' ? 'nextFollowUpOn' : 'createdAt';
  paging.desc = change.sort ? change.desc : true;
}

/** 只有待處理的待辦才需要標示逾期；已完成的灰掉。 */
function isOpen(row: FollowUpRow) {
  return !!row.nextFollowUpOn && row.status === 'pending';
}

const sorting = computed<SortingState>(() => [{ id: paging.sort, desc: paging.desc }]);
const col = dataColumns<FollowUpRow>();
const columns = [
  col.accessor('nextFollowUpOn', { header: '行程日期', enableSorting: true, meta: { width: 150 } }),
  col.accessor('status', { header: '狀態', meta: { width: 90 } }),
  col.accessor('summary', { header: '主旨' }),
  col.accessor('type', { header: '類型', meta: { width: 80 } }),
  col.accessor((row) => row.project?.name ?? '', { id: 'project', header: '專案／客戶', meta: { width: 240 } }),
  col.accessor('contactName', { header: '對象', meta: { width: 100 } }),
  col.accessor((row) => row.createdBy.displayName ?? '', { id: 'createdBy', header: '撰寫人', meta: { width: 100 } }),
  col.accessor('createdAt', { header: '記錄時間', enableSorting: true, meta: { width: 140 } }),
];
</script>

<template>
  <a-space direction="vertical" :size="16" style="width: 100%">
    <a-card :bordered="false" :body-style="{ paddingBottom: '8px' }">
      <a-row :gutter="[12, 12]">
        <a-col :xs="24" :md="6">
          <a-input-search v-model:value="keywordInput" placeholder="主旨、內容、對象、專案、客戶名稱或簡稱" allow-clear @search="search" />
        </a-col>
        <a-col :xs="12" :md="3">
          <a-select v-model:value="filters.type" :options="FOLLOW_UP_TYPES" allow-clear placeholder="全部類型" style="width: 100%" @change="onFilterChange" />
        </a-col>
        <a-col :xs="12" :md="3">
          <a-select v-model:value="filters.status" :options="FOLLOW_UP_STATUSES" allow-clear placeholder="全部狀態" style="width: 100%" @change="onFilterChange" />
        </a-col>
        <a-col :xs="12" :md="3">
          <UserSelect v-model:value="filters.createdBy" allow-clear placeholder="撰寫人" @change="onFilterChange" />
        </a-col>
        <a-col v-if="canFilterDepartment" :xs="12" :md="3">
          <a-tree-select
            v-model:value="filters.departmentId"
            :tree-data="departmentTree"
            allow-clear
            tree-default-expand-all
            placeholder="全部部門"
            style="width: 100%"
            @change="onFilterChange"
          />
        </a-col>
        <a-col :xs="24" :md="6">
          <a-range-picker v-model:value="filters.range" :placeholder="['記錄日期起', '記錄日期迄']" style="width: 100%" @change="onFilterChange" />
        </a-col>
        <a-col :span="24" class="bar">
          <span class="muted">資料範圍：{{ DATA_SCOPE_LABELS[me?.scope.dataScope ?? 'own'] }}（依專案所屬部門）</span>
          <a-button @click="reset">清除條件</a-button>
        </a-col>
      </a-row>
    </a-card>

    <a-card :bordered="false">
      <a-alert
        v-if="list.isError.value"
        type="error"
        show-icon
        style="margin-bottom: 12px"
        :message="(list.error.value as Error | null)?.message || '跟進紀錄載入失敗'"
      >
        <template #action>
          <a-button size="small" @click="list.refetch()">重新載入</a-button>
        </template>
      </a-alert>
      <DataTable
        :data="list.data.value?.items ?? []"
        :columns="columns"
        row-key="id"
        :loading="list.isFetching.value"
        :pagination="{ page: paging.page, pageSize: paging.pageSize, total: list.data.value?.total ?? 0, showSizeChanger: true }"
        :sorting="sorting"
        :scroll-x="1180"
        @change="onTableChange"
      >
        <template #cell="{ columnId, record }">
          <template v-if="columnId === 'createdAt'">{{ dayjs(record.createdAt).format('YYYY-MM-DD HH:mm') }}</template>
          <template v-else-if="columnId === 'type'">{{ followUpTypeLabel(record.type) }}</template>
          <template v-else-if="columnId === 'project'">
            <a v-if="record.project" :href="withBasePath(`/projects/detail?id=${record.project.id}&tab=followups`)">{{ record.project.projectNo }} {{ record.project.name }}</a>
            <span v-else class="muted">—</span>
            <div v-if="record.clientName" class="sub">{{ record.clientName }}</div>
          </template>
          <template v-else-if="columnId === 'contactName'">{{ record.contactName || '—' }}</template>
          <template v-else-if="columnId === 'nextFollowUpOn'">
            <span v-if="record.nextFollowUpOn" :class="['due', isOpen(record) ? followUpDue(record.nextFollowUpOn, record.project?.status).state : 'inactive']">
              {{ followUpWhen(record.nextFollowUpOn, record.nextFollowUpTime) }}
            </span>
            <span v-else class="muted">—</span>
          </template>
          <template v-else-if="columnId === 'status'">
            <template v-if="record.nextFollowUpOn">
              <a-tag class="app-display-tag" v-if="record.status === 'pending'" color="blue">待處理</a-tag>
              <a-tag class="app-display-tag" v-else color="green">已完成</a-tag>
            </template>
            <a-tag v-else class="app-display-tag" title="沒有行程日期，只是單純記錄">紀錄</a-tag>
          </template>
        </template>
        <template #expanded="{ record }">
          <div class="content">{{ record.content ?? '（沒有內容）' }}</div>
          <div v-if="record.completedBy" class="muted">由 {{ record.completedBy.displayName ?? '—' }} 標為完成<template v-if="record.completedAt">於 {{ dayjs(record.completedAt).format('YYYY-MM-DD HH:mm') }}</template></div>
        </template>
      </DataTable>
    </a-card>
  </a-space>
</template>

<style scoped>
.bar {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}
.muted {
  color: #888;
}
/* 行程日期帶時間時不換行，日期與時間才不會被拆成兩行。 */
.due {
  white-space: nowrap;
}
.due.overdue {
  color: #cf1322;
  font-weight: 500;
}
.due.inactive {
  color: #bbb;
}
.content {
  white-space: pre-wrap;
}
.sub {
  margin-top: 2px;
  font-size: 12px;
  color: #8c8c8c;
}
</style>
