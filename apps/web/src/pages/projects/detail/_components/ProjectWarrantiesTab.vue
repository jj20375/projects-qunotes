<script setup lang="ts">
/**
 * @component ProjectWarrantiesTab
 * 專案的保固書（可多張，直接掛在專案下、編號由系統產生）。
 *
 * - 保固書可勾選「附保固本票」，保固結束後要向客戶取回；列上可直接「登記取回」或「改回未取回」。
 * - 狀態與剩餘天數由後端依日期計算：過期後剩餘天數為負數；已過保且本票未取回以紅色標示。
 * - 存檔後後端依保固書重算專案狀態（執行中／已完成 → 保固中 → 已過保 → 已結案，改回未取回時可退回），有變更會提示並通知上層重新載入專案。
 * - 有兩張以上保固書時，上方畫出保固時間軸：依開始日排先後，重疊期間標底色，並標示今天（見 WarrantyTimeline）。
 * - 展開列可管理保固書附件（例如保固書、本票掃描檔）。
 */
import { reactive, ref } from 'vue';
import dayjs, { type Dayjs } from 'dayjs';
import { message, Modal } from 'ant-design-vue';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/vue-query';
import DataTable, { type TableChange } from '@/app/components/DataTable.vue';
import { dataColumns } from '@/shared/table/data-table';
import AttachmentList from '@/app/components/AttachmentList.vue';
import WarrantyTimeline from './WarrantyTimeline.vue';
import type { ProjectDetail } from '@/shared/services/business-service';
import {
  deleteWarrantyApi,
  listWarrantiesApi,
  saveWarrantyApi,
  type Warranty,
  type WarrantyInput,
  type WarrantySaveResult,
  type WarrantyState,
} from '@/shared/services/document-service';
import { formatMoney, projectStatusLabel } from '@/shared/types/business';

const props = defineProps<{ project: ProjectDetail }>();
const emit = defineEmits<{ changed: [] }>();
const queryClient = useQueryClient();
// 搜尋與分頁由後端處理：換頁、換每頁筆數都會重新向 API 取資料。
const paging = reactive({ page: 1, pageSize: 20 });
const warranties = useQuery({
  queryKey: ['warranties', props.project.id, paging],
  queryFn: () => listWarrantiesApi(props.project.id, { ...paging }),
  placeholderData: keepPreviousData,
});
// 時間軸要看整個專案的保固書，不能只拿分頁列表的那一頁；寫入後 invalidate ['warranties', 專案] 會連它一起更新。
const timeline = useQuery({
  queryKey: ['warranties', props.project.id, 'timeline'],
  queryFn: () => listWarrantiesApi(props.project.id, { page: 1, pageSize: 200 }),
});
function onTableChange(change: TableChange) {
  Object.assign(paging, { page: change.page, pageSize: change.pageSize });
}

const stateLabels: Record<WarrantyState, [string, string]> = {
  not_started: ['尚未開始', 'default'],
  active: ['保固中', 'green'],
  expiring: ['即將到期', 'orange'],
  expired: ['已過保', 'default'],
  note_outstanding: ['已過保・本票未取回', 'red'],
  note_returned: ['本票已取回', 'purple'],
};

const formOpen = ref(false);
const form = reactive<Partial<Warranty> & { period?: Dayjs[]; returnedOn?: Dayjs | null }>({});
const saving = ref(false);

function open(row: Warranty | null) {
  Object.keys(form).forEach((key) => delete (form as Record<string, unknown>)[key]);
  Object.assign(
    form,
    row
      ? { ...row, period: [dayjs(row.startDate), dayjs(row.endDate)], returnedOn: row.promissoryNoteReturnedOn ? dayjs(row.promissoryNoteReturnedOn) : null }
      : // 新增時預設勾選附保固本票；不需要的人再取消勾選。
        { period: [dayjs(), dayjs().add(1, 'year').subtract(1, 'day')], hasPromissoryNote: true, returnedOn: null },
  );
  formOpen.value = true;
}

/** 列上的資料轉成存檔輸入，供「登記取回／改回未取回」只改本票取回日。 */
function inputOf(row: Warranty): WarrantyInput {
  return {
    id: row.id,
    subject: row.subject,
    startDate: row.startDate,
    endDate: row.endDate,
    terms: row.terms,
    note: row.note,
    hasPromissoryNote: row.hasPromissoryNote,
    promissoryNoteAmount: row.promissoryNoteAmount,
    promissoryNoteReturnedOn: row.promissoryNoteReturnedOn,
  };
}

async function afterSave(result: WarrantySaveResult, done: string) {
  await queryClient.invalidateQueries({ queryKey: ['warranties', props.project.id] });
  if (result.projectStatus) message.info(`${done}；專案已自動變更為「${projectStatusLabel(result.projectStatus)}」`, 5);
  else message.success(done);
  emit('changed');
}

async function save() {
  saving.value = true;
  try {
    const [start, end] = form.period ?? [];
    const hasNote = !!form.hasPromissoryNote;
    const result = await saveWarrantyApi(props.project.id, {
      id: form.id,
      subject: form.subject,
      startDate: start?.format('YYYY-MM-DD'),
      endDate: end?.format('YYYY-MM-DD'),
      terms: form.terms ?? null,
      note: form.note ?? null,
      hasPromissoryNote: hasNote,
      promissoryNoteAmount: hasNote ? (form.promissoryNoteAmount ?? null) : null,
      promissoryNoteReturnedOn: hasNote && form.returnedOn ? form.returnedOn.format('YYYY-MM-DD') : null,
    });
    formOpen.value = false;
    await afterSave(result, '保固書已儲存');
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    saving.value = false;
  }
}

// 登記取回：預設今天，可改成實際取回日（不可晚於今天，後端也會檢查）。
const returning = reactive<{ row: Warranty | null; date: Dayjs | null; saving: boolean }>({ row: null, date: null, saving: false });

async function confirmReturn() {
  if (!returning.row || !returning.date) return;
  returning.saving = true;
  try {
    const result = await saveWarrantyApi(props.project.id, { ...inputOf(returning.row), promissoryNoteReturnedOn: returning.date.format('YYYY-MM-DD') });
    returning.row = null;
    await afterSave(result, '已登記本票取回');
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    returning.saving = false;
  }
}

function undoReturn(row: Warranty) {
  Modal.confirm({
    title: `把「${row.subject}」的本票改回未取回？`,
    content: '取回日會清除。若專案因此不再全部完成，已結案的專案會自動退回已過保（仍在保固期內則回到保固中）。',
    okText: '改回未取回',
    onOk: async () => {
      try {
        const result = await saveWarrantyApi(props.project.id, { ...inputOf(row), promissoryNoteReturnedOn: null });
        await afterSave(result, '已改回未取回');
      } catch (error) {
        message.error((error as Error).message);
      }
    },
  });
}

function remove(row: Warranty) {
  Modal.confirm({
    title: `刪除保固書「${row.subject}」？`,
    okType: 'danger',
    onOk: async () => {
      try {
        const result = await deleteWarrantyApi(row.id);
        await afterSave(result, '保固書已刪除');
      } catch (error) {
        message.error((error as Error).message);
      }
    },
  });
}

const col = dataColumns<Warranty>();
const columns = [
  col.accessor('subject', { header: '保固書名稱', meta: { width: 220 } }),
  col.accessor('startDate', { header: '保固期間', meta: { width: 200 } }),
  col.accessor('remainingDays', { header: '剩餘天數', meta: { width: 90, align: 'right' } }),
  col.accessor('hasPromissoryNote', { header: '保固本票', meta: { width: 190 } }),
  col.accessor('state', { header: '狀態', meta: { width: 150 } }),
  col.accessor('attachmentCount', { header: '附件', meta: { width: 60 } }),
  col.display({ id: 'ops', header: '', meta: { width: 190 } }),
];
</script>

<template>
  <WarrantyTimeline v-if="(timeline.data.value?.items.length ?? 0) >= 2" :items="timeline.data.value?.items ?? []" :state-labels="stateLabels" />
  <div class="toolbar">
    <a-button v-if="warranties.data.value?.canCreate" type="primary" @click="open(null)">新增保固書</a-button>
  </div>
  <DataTable
    :data="warranties.data.value?.items ?? []"
    :columns="columns"
    row-key="id"
    size="small"
    :loading="warranties.isFetching.value"
    :pagination="{ page: paging.page, pageSize: paging.pageSize, total: warranties.data.value?.total ?? 0, showSizeChanger: true, showTotal: (t: number) => `共 ${t} 筆` }"
    :scroll-x="1140"
    @change="onTableChange"
  >
    <template #cell="{ columnId, record }">
      <template v-if="columnId === 'subject'">
        <div>{{ record.subject }}</div>
        <div class="muted">編號 {{ record.warrantyNo }}</div>
      </template>
      <template v-else-if="columnId === 'startDate'">{{ record.startDate }} ~ {{ record.endDate }}</template>
      <template v-else-if="columnId === 'remainingDays'">
        <span :class="{ negative: record.remainingDays < 0 }">{{ record.remainingDays }} 天</span>
      </template>
      <template v-else-if="columnId === 'hasPromissoryNote'">
        <template v-if="record.hasPromissoryNote">
          <div>附本票<template v-if="record.promissoryNoteAmount !== null">　{{ formatMoney(record.promissoryNoteAmount) }}</template></div>
          <div v-if="record.promissoryNoteReturnedOn" class="muted">{{ record.promissoryNoteReturnedOn }} 取回<template v-if="record.promissoryNoteReturnedBy">（{{ record.promissoryNoteReturnedBy }}）</template></div>
          <div v-else class="muted">尚未取回</div>
        </template>
        <span v-else class="muted">無</span>
      </template>
      <template v-else-if="columnId === 'state'">
        <a-tag class="app-display-tag" :color="stateLabels[record.state as WarrantyState][1]">{{ stateLabels[record.state as WarrantyState][0] }}</a-tag>
      </template>
      <template v-else-if="columnId === 'ops'">
        <template v-if="warranties.data.value?.canUpdate">
          <a-button v-if="record.hasPromissoryNote && !record.promissoryNoteReturnedOn" type="link" size="small" @click="Object.assign(returning, { row: record, date: dayjs() })">登記取回</a-button>
          <a-button v-if="record.hasPromissoryNote && record.promissoryNoteReturnedOn" type="link" size="small" @click="undoReturn(record)">改回未取回</a-button>
          <a-button type="link" size="small" @click="open(record)">編輯</a-button>
        </template>
        <a-button v-if="warranties.data.value?.canDelete" type="link" size="small" danger @click="remove(record)">刪除</a-button>
      </template>
    </template>
    <template #expanded="{ record }">
      <AttachmentList owner-type="warranty" :owner-id="record.id" category="保固書" @changed="queryClient.invalidateQueries({ queryKey: ['warranties', project.id] })" />
    </template>
    <template #empty><a-empty description="還沒有保固書" /></template>
  </DataTable>

  <a-modal v-model:open="formOpen" :title="form.id ? '編輯保固書' : '新增保固書'" :confirm-loading="saving" ok-text="儲存" @ok="save">
    <a-form layout="vertical">
      <a-form-item v-if="form.warrantyNo" label="編號"><span class="muted">{{ form.warrantyNo }}（系統產生）</span></a-form-item>
      <a-form-item label="保固書名稱" required><a-input v-model:value="form.subject" :maxlength="200" placeholder="例如：伺服器硬體保固" /></a-form-item>
      <a-form-item label="保固期間" required><a-range-picker v-model:value="form.period" style="width: 100%" /></a-form-item>
      <a-form-item>
        <a-checkbox v-model:checked="form.hasPromissoryNote">附保固本票（保固結束後要向客戶取回）</a-checkbox>
      </a-form-item>
      <a-row v-if="form.hasPromissoryNote" :gutter="12">
        <a-col :span="12">
          <a-form-item label="本票金額"><a-input-number v-model:value="form.promissoryNoteAmount" :min="0" :precision="0" style="width: 100%" placeholder="選填" /></a-form-item>
        </a-col>
        <a-col :span="12">
          <a-form-item label="本票取回日" extra="尚未取回請留空；清除即改回未取回。">
            <a-date-picker v-model:value="form.returnedOn" :disabled-date="(d: Dayjs) => d.isAfter(dayjs(), 'day')" allow-clear style="width: 100%" />
          </a-form-item>
        </a-col>
      </a-row>
      <a-form-item label="保固條款"><a-textarea v-model:value="form.terms" :rows="3" /></a-form-item>
      <a-form-item label="備註"><a-textarea v-model:value="form.note" :rows="2" /></a-form-item>
    </a-form>
  </a-modal>

  <a-modal
    :open="!!returning.row"
    :title="`登記本票取回：${returning.row?.subject ?? ''}`"
    ok-text="登記取回"
    :confirm-loading="returning.saving"
    @ok="confirmReturn"
    @cancel="returning.row = null"
  >
    <p>取回日期</p>
    <a-date-picker v-model:value="returning.date" :disabled-date="(d: Dayjs) => d.isAfter(dayjs(), 'day')" :allow-clear="false" style="width: 100%" />
    <p class="muted hint">若專案的保固書因此全部完成（本票皆已取回，或沒附本票的保固皆已到期），專案會自動結案；之後仍可改回未取回。</p>
  </a-modal>
</template>

<style scoped>
.toolbar {
  display: flex;
  justify-content: flex-end;
  margin-bottom: 12px;
}
.muted {
  color: #8c8c8c;
  font-size: 12px;
}
.negative {
  color: #cf1322;
}
.hint {
  margin-top: 12px;
}
</style>
