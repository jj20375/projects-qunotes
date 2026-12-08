<script setup lang="ts">
/**
 * @component ProfileModal
 * 個人資訊與有效權限檢視視窗：從頁首右上角使用者選單開啟，集中顯示帳號基本資料、
 * 目前工作範圍／部門／資料範圍，以及計算後生效的功能權限清單。
 */
import DataTable from '@/app/components/DataTable.vue';
import { dataColumns } from '@/shared/table/data-table';
import type { Me } from '@/shared/types/auth';
import { ACTION_LABELS, DATA_SCOPE_LABELS, type PermissionGrant } from '@/shared/types/permissions';

defineProps<{ open: boolean; me: Me }>();
const emit = defineEmits<{ close: [] }>();

const col = dataColumns<PermissionGrant>();
const grantColumns = [
  col.accessor('code', { header: '資源', meta: { width: 170 } }),
  col.accessor('actions', { header: '動作', meta: { width: 200 } }),
  col.accessor('options', { header: '子功能' }),
];
</script>

<template>
  <a-modal
    :open="open"
    title="個人資訊"
    width="720px"
    :footer="null"
    @cancel="emit('close')"
  >
    <a-space direction="vertical" :size="16" style="width: 100%">
      <a-descriptions bordered :column="{ xs: 1, sm: 2 }" size="small">
        <a-descriptions-item label="姓名">
          {{ me.user.displayName }}
          <a-tag class="app-display-tag" v-if="me.scope.isRootAdmin" color="gold" style="margin-left: 6px">主管理員</a-tag>
          <a-tag class="app-display-tag" v-if="me.user.isSystemUser" color="purple" style="margin-left: 6px">平台帳號</a-tag>
        </a-descriptions-item>
        <a-descriptions-item label="登入帳號">{{ me.user.account }}</a-descriptions-item>
        <a-descriptions-item label="Email">{{ me.user.email || '—' }}</a-descriptions-item>
        <a-descriptions-item label="工作範圍">
          {{ me.scope.kind === 'platform' ? '平台管理' : me.scope.companyName }}
        </a-descriptions-item>
        <a-descriptions-item v-if="me.scope.kind === 'company'" label="所屬部門">
          {{ me.scope.departmentName ?? '—' }}
        </a-descriptions-item>
        <a-descriptions-item v-if="me.scope.kind === 'company'" label="資料範圍">
          {{ DATA_SCOPE_LABELS[me.scope.dataScope] ?? me.scope.dataScope }}
        </a-descriptions-item>
      </a-descriptions>

      <a-collapse :bordered="false" ghost>
        <a-collapse-panel key="grants" :header="`我的有效權限（${me.grants.length} 項）`">
          <DataTable :data="me.grants" :columns="grantColumns" row-key="code" size="small" :scroll-x="560" :scroll-y="320">
            <template #cell="{ columnId, record }">
              <template v-if="columnId === 'code'">{{ record.name ?? record.code }}</template>
              <template v-else-if="columnId === 'actions'">
                <a-tag class="app-display-tag" v-for="action in record.actions" :key="action">{{ ACTION_LABELS[action] }}</a-tag>
              </template>
              <template v-else-if="columnId === 'options'">
                <a-tag class="app-display-tag" v-for="(option, index) in record.options" :key="option" color="blue">{{ record.optionNames?.[index] ?? option }}</a-tag>
              </template>
            </template>
          </DataTable>
        </a-collapse-panel>
      </a-collapse>
    </a-space>
  </a-modal>
</template>
