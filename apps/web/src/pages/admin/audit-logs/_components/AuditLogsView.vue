<script setup lang="ts">
/**
 * @component AuditLogsView
 * 公司稽核日誌查詢與防外洩內控介面（/admin/audit-logs）：
 * - 頂部提供近 7 日內控摘要快篩（全部、資料匯出與下載、權限與安全、刪除與作廢）
 * - 支援對象類型、操作人（遠端搜尋）、台灣時間日期區間與關鍵字查詢（皆由後端處理）
 * - 表格可展開對比異動前／後 JSON 快照
 */
import { computed, reactive, ref, watch } from 'vue';
import type { Dayjs } from 'dayjs';
import { keepPreviousData, useQuery } from '@tanstack/vue-query';
import DataTable, { type TableChange } from '@/app/components/DataTable.vue';
import RemoteSelect, { type RemoteOption } from '@/app/components/RemoteSelect.vue';
import { dataColumns, paramsToSorting } from '@/shared/table/data-table';
import { searchDirectoryUsersApi, type DirectoryUser } from '@/shared/services/business-service';
import {
  AUDIT_ACTION_LABELS,
  AUDIT_ENTITY_LABELS,
  listAuditLogsApi,
  type AuditLogItem,
  type AuditRiskLevel,
  type AuditRiskPreset,
} from '@/shared/services/audit-log-service';
import { formatDateTime } from '@/shared/types/business';

const query = reactive({
  riskPreset: 'all' as AuditRiskPreset,
  entityType: '',
  actorUserId: undefined as string | undefined,
  fromDate: undefined as string | undefined,
  toDate: undefined as string | undefined,
  keyword: '',
  sort: null as string | null,
  desc: true,
  page: 1,
  pageSize: 20,
});

const searchInput = ref('');
const dateRange = ref<[Dayjs, Dayjs] | null>(null);
let searchTimer: ReturnType<typeof setTimeout> | undefined;

watch(searchInput, (value) => {
  clearTimeout(searchTimer);
  searchTimer = setTimeout(() => {
    query.keyword = value;
    query.page = 1;
  }, 300);
});

watch(dateRange, (value) => {
  query.fromDate = value?.[0]?.format('YYYY-MM-DD');
  query.toDate = value?.[1]?.format('YYYY-MM-DD');
  query.page = 1;
});

const logsQuery = useQuery({
  queryKey: ['admin-audit-logs', query],
  queryFn: () => listAuditLogsApi({ ...query }),
  placeholderData: keepPreviousData,
});

const data = computed(() => logsQuery.data.value);
const sorting = computed(() => paramsToSorting(query.sort, query.desc, 'createdAt'));

const fetchActors = async (keyword: string): Promise<RemoteOption<DirectoryUser>[]> =>
  (await searchDirectoryUsersApi({ keyword, limit: 20 })).map((user) => ({
    value: user.userId,
    label: user.departmentName ? `${user.displayName}（${user.departmentName}）` : user.displayName,
    raw: user,
  }));

function selectPreset(preset: AuditRiskPreset) {
  query.riskPreset = preset;
  query.page = 1;
}

function resetFilters() {
  query.riskPreset = 'all';
  query.entityType = '';
  query.actorUserId = undefined;
  query.fromDate = undefined;
  query.toDate = undefined;
  query.keyword = '';
  query.page = 1;
  searchInput.value = '';
  dateRange.value = null;
}

function onTableChange(change: TableChange) {
  query.page = change.page;
  query.pageSize = change.pageSize;
  query.sort = change.sort;
  query.desc = change.desc;
}

const riskMeta: Record<AuditRiskLevel, { label: string; color: string }> = {
  high: { label: '高風險', color: 'red' },
  medium: { label: '留意', color: 'orange' },
  normal: { label: '一般', color: 'default' },
};

function entityLabel(code: string): string {
  return AUDIT_ENTITY_LABELS[code] ?? code;
}

function actionLabel(code: string): string {
  return AUDIT_ACTION_LABELS[code] ?? code;
}

function formatJson(raw: string | null): string {
  if (!raw) return '（無紀錄）';
  try {
    return JSON.stringify(JSON.parse(raw), null, 2);
  } catch {
    return raw;
  }
}

const col = dataColumns<AuditLogItem>();
const columns = [
  col.accessor('createdAt', { header: '時間', enableSorting: true, meta: { width: 165 } }),
  col.accessor('riskLevel', { header: '風險', meta: { width: 85 } }),
  col.accessor('actorName', { header: '操作人員', meta: { width: 150 } }),
  col.accessor('entityType', { header: '對象類型', enableSorting: true, meta: { width: 140 } }),
  col.accessor('action', { header: '操作動作', enableSorting: true, meta: { width: 150 } }),
  col.accessor('ip', { header: '來源 IP', meta: { width: 140 } }),
  col.display({ id: 'summary', header: '變更摘要', meta: { width: 280 } }),
];

function previewSummary(row: AuditLogItem): string {
  const source = row.afterJson ?? row.beforeJson;
  if (!source) return '—';
  return source.length > 100 ? `${source.slice(0, 100)}…` : source;
}
</script>

<template>
  <a-space direction="vertical" :size="16" style="width: 100%">
    <div class="preset-grid">
      <button
        type="button"
        class="preset-card"
        :class="{ active: query.riskPreset === 'all' }"
        @click="selectPreset('all')"
      >
        <div class="preset-title">全部稽核紀錄</div>
        <div class="preset-desc">檢視本公司所有系統操作與異動軌跡</div>
      </button>

      <button
        type="button"
        class="preset-card medium"
        :class="{ active: query.riskPreset === 'export' }"
        @click="selectPreset('export')"
      >
        <div class="preset-head">
          <span class="preset-title">資料匯出與下載</span>
          <a-tag class="app-display-tag" color="orange">近 7 日 {{ data?.stats.exportCount7d ?? 0 }} 次</a-tag>
        </div>
        <div class="preset-desc">客戶清單匯出、報價單 PDF／Excel 匯出與附件下載</div>
      </button>

      <button
        type="button"
        class="preset-card high"
        :class="{ active: query.riskPreset === 'security' }"
        @click="selectPreset('security')"
      >
        <div class="preset-head">
          <span class="preset-title">權限與安全異動</span>
          <a-tag class="app-display-tag" color="red">近 7 日 {{ data?.stats.securityCount7d ?? 0 }} 次</a-tag>
        </div>
        <div class="preset-desc">角色權限覆寫、成員停啟用、重設密碼與異常 Token 警示</div>
      </button>

      <button
        type="button"
        class="preset-card high"
        :class="{ active: query.riskPreset === 'destructive' }"
        @click="selectPreset('destructive')"
      >
        <div class="preset-head">
          <span class="preset-title">刪除與作廢操作</span>
          <a-tag class="app-display-tag" color="volcano">近 7 日 {{ data?.stats.destructiveCount7d ?? 0 }} 次</a-tag>
        </div>
        <div class="preset-desc">專案、報價、發票作廢與各類單據刪除紀錄</div>
      </button>
    </div>

    <a-card :bordered="false">
      <div class="filter-bar">
        <a-space wrap :size="10">
          <a-select
            v-model:value="query.entityType"
            style="width: 160px"
            placeholder="對象類型"
            @change="query.page = 1"
          >
            <a-select-option value="">全部對象類型</a-select-option>
            <a-select-option v-for="(label, key) in AUDIT_ENTITY_LABELS" :key="key" :value="key">
              {{ label }}
            </a-select-option>
          </a-select>

          <RemoteSelect
            v-model:value="query.actorUserId"
            :fetch="fetchActors"
            placeholder="篩選操作人員"
            style="width: 190px"
            @update:value="query.page = 1"
          />

          <a-range-picker v-model:value="dateRange" :placeholder="['起日', '迄日']" />

          <a-input-search
            v-model:value="searchInput"
            placeholder="搜尋 IP、動作、人員或 JSON 內容"
            allow-clear
            style="width: 260px"
          />

          <a-button @click="resetFilters">重設條件</a-button>
        </a-space>
      </div>

      <DataTable
        :data="data?.items ?? []"
        :columns="columns"
        row-key="id"
        :loading="logsQuery.isFetching.value"
        :sorting="sorting"
        :scroll-x="1120"
        :pagination="{
          page: data?.page ?? query.page,
          pageSize: data?.pageSize ?? query.pageSize,
          total: data?.total ?? 0,
          showSizeChanger: true,
          showTotal: (total) => `共 ${total} 筆稽核紀錄`,
        }"
        empty-text="沒有符合條件的稽核紀錄"
        @change="onTableChange"
      >
        <template #cell="{ columnId, record }">
          <template v-if="columnId === 'createdAt'">
            {{ formatDateTime(record.createdAt) }}
          </template>
          <template v-else-if="columnId === 'riskLevel'">
            <a-tag class="app-display-tag" :color="riskMeta[record.riskLevel].color">
              {{ riskMeta[record.riskLevel].label }}
            </a-tag>
          </template>
          <template v-else-if="columnId === 'actorName'">
            <div>{{ record.actorName }}</div>
            <div v-if="record.actorAccount" class="sub-code">{{ record.actorAccount }}</div>
          </template>
          <template v-else-if="columnId === 'entityType'">
            <span>{{ entityLabel(record.entityType) }}</span>
            <div class="sub-code">{{ record.entityType }}</div>
          </template>
          <template v-else-if="columnId === 'action'">
            <span>{{ actionLabel(record.action) }}</span>
            <div class="sub-code">{{ record.action }}</div>
          </template>
          <template v-else-if="columnId === 'ip'">
            <code>{{ record.ip || '—' }}</code>
          </template>
          <template v-else-if="columnId === 'summary'">
            <span class="json-preview">{{ previewSummary(record) }}</span>
          </template>
        </template>

        <template #expanded="{ record }">
          <div class="expanded-wrap">
            <div class="expanded-meta">
              <span><strong>紀錄 ID：</strong><code>{{ record.id }}</code></span>
              <span v-if="record.entityId"><strong>對象 ID：</strong><code>{{ record.entityId }}</code></span>
            </div>
            <div class="diff-grid">
              <div class="diff-col">
                <div class="diff-title">異動前（Before）</div>
                <pre class="json-box">{{ formatJson(record.beforeJson) }}</pre>
              </div>
              <div class="diff-col">
                <div class="diff-title">異動後（After）</div>
                <pre class="json-box">{{ formatJson(record.afterJson) }}</pre>
              </div>
            </div>
          </div>
        </template>
      </DataTable>
    </a-card>
  </a-space>
</template>

<style scoped>
.preset-grid {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 12px;
}
@media (max-width: 1100px) {
  .preset-grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}
@media (max-width: 600px) {
  .preset-grid {
    grid-template-columns: 1fr;
  }
}
.preset-card {
  text-align: left;
  background: #fff;
  border: 1px solid #e8e8e8;
  border-radius: 10px;
  padding: 14px 16px;
  cursor: pointer;
  transition: border-color 0.15s, box-shadow 0.15s, background-color 0.15s;
}
.preset-card:hover {
  border-color: #91caff;
}
.preset-card.active {
  border-color: #1677ff;
  background: #f0f7ff;
  box-shadow: 0 0 0 2px rgba(22, 119, 255, 0.12);
}
.preset-card.medium.active {
  border-color: #fa8c16;
  background: #fff7e6;
  box-shadow: 0 0 0 2px rgba(250, 140, 22, 0.12);
}
.preset-card.high.active {
  border-color: #f5222d;
  background: #fff2f0;
  box-shadow: 0 0 0 2px rgba(245, 34, 45, 0.12);
}
.preset-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
}
.preset-title {
  font-size: 15px;
  font-weight: 600;
  color: #1f1f1f;
}
.preset-desc {
  font-size: 12px;
  color: #8c8c8c;
  margin-top: 6px;
  line-height: 1.45;
}
.filter-bar {
  margin-bottom: 16px;
}
.sub-code {
  font-size: 11px;
  color: #8c8c8c;
  font-family: ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, monospace;
}
.json-preview {
  font-size: 12px;
  color: #595959;
  font-family: ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, monospace;
  word-break: break-all;
}
.expanded-wrap {
  padding: 6px 4px;
}
.expanded-meta {
  display: flex;
  flex-wrap: wrap;
  gap: 16px;
  font-size: 12px;
  color: #595959;
  margin-bottom: 10px;
}
.diff-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
}
@media (max-width: 768px) {
  .diff-grid {
    grid-template-columns: 1fr;
  }
}
.diff-title {
  font-size: 12px;
  font-weight: 600;
  color: #595959;
  margin-bottom: 4px;
}
.json-box {
  margin: 0;
  padding: 10px 12px;
  border-radius: 6px;
  background: #fafafa;
  border: 1px solid #f0f0f0;
  font-size: 12px;
  line-height: 1.5;
  max-height: 280px;
  overflow: auto;
  white-space: pre-wrap;
  word-break: break-word;
}
</style>
