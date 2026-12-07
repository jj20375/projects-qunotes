<script setup lang="ts">
/**
 * @component ProjectFormModal
 * 專案新增／編輯，分成基本資料、時程、金額與說明四個區塊。部門只列出自己資料範圍內可選的部門由後端把關（超出會回 400）；
 * 新增時可一併指定成員（需 projects:assign_member）。
 * 時程只有「預計完成日」可填：下單日期取最早的有效訂單、實際完成日取專案進入完工狀態的日期，兩者由後端帶出、這裡唯讀。
 * 編輯時可一併變更專案狀態（走狀態變更 API，會留下狀態紀錄）；改成未成案必須填原因。
 */
import { computed, reactive, ref, watch } from 'vue';
import dayjs, { type Dayjs } from 'dayjs';
import { message } from 'ant-design-vue';
import { useQuery } from '@tanstack/vue-query';
import ClientSelect from '@/app/components/ClientSelect.vue';
import UserSelect from '@/app/components/UserSelect.vue';
import MemberPickerModal from '@/app/components/MemberPickerModal.vue';
import { useMe } from '@/app/composables/use-me';
import { COMPLETION_STATUSES, durationDays } from '@/shared/utils/project-overview';
import { PROJECT_STATUSES, projectStatusLabel } from '@/shared/types/business';
import {
  changeProjectStatusApi,
  createProjectApi,
  listDirectoryDepartmentsApi,
  updateProjectApi,
  type ProjectDetail,
  type DirectoryMember,
  type ProjectMember,
} from '@/shared/services/business-service';

const props = defineProps<{ open: boolean; project?: ProjectDetail | null; defaultClientId?: string }>();
const emit = defineEmits<{ close: []; saved: [id: string] }>();
const { me, can, canOption } = useMe();

const departments = useQuery({ queryKey: ['directory-departments'], queryFn: listDirectoryDepartmentsApi });
const departmentTree = computed(() => {
  const rows = departments.data.value ?? [];
  const build = (parentId: string | null): unknown[] => rows.filter((row) => row.parentId === parentId).map((row) => ({ value: row.id, title: row.name, children: build(row.id) }));
  return build(null);
});

const form = reactive({
  name: '',
  clientId: undefined as string | undefined,
  departmentId: undefined as string | undefined,
  ownerUserId: undefined as string | undefined,
  endDate: undefined as Dayjs | undefined,
  expectedAmount: null as number | null,
  contractAmount: null as number | null,
  contractTotal: null as number | null,
  description: '',
  status: '',
  statusReason: '',
});
const members = ref<ProjectMember[]>([]);
const pickerOpen = ref(false);
const projectRoleOptions = [{ value: 'manager', label: '管理' }, { value: 'member', label: '成員' }, { value: 'viewer', label: '檢視' }];
// 從名單勾選的人加進成員清單（預設「成員」），已在清單裡的不重複加入。
function addMembers(picked: DirectoryMember[]) {
  for (const user of picked) {
    if (!members.value.some((member) => member.userId === user.userId)) members.value.push({ userId: user.userId, displayName: user.displayName, departmentName: user.departmentName, projectRole: 'member' });
  }
}
const saving = ref(false);
const isEdit = computed(() => !!props.project);
const canAssignMembers = computed(() => canOption('projects', 'assign_member'));

const schedule = computed(() => props.project?.overview?.schedule ?? null);
const orderDate = computed(() => schedule.value?.orderDate ?? null);
const orderDateHint = computed(() => {
  if (!isEdit.value) return '建立訂單後自動帶入';
  if (!can('orders')) return '沒有訂單檢視權限';
  return orderDate.value ? '取自最早的有效訂單，改訂單日期才會變' : '尚無有效訂單，建立訂單後自動帶入';
});
// 完工期限跟著正在編輯的預計完成日即時換算，不必存檔才看得到。
const duration = computed(() => durationDays(orderDate.value, form.endDate ? form.endDate.format('YYYY-MM-DD') : null));
const durationText = computed(() => (duration.value === null ? '—' : `下單後 ${duration.value} 日曆天`));
const disabledEndDate = (date: Dayjs) => !!orderDate.value && date.isBefore(dayjs(orderDate.value), 'day');
const completionStatusText = COMPLETION_STATUSES.map(projectStatusLabel).join('、');
// 可選狀態＝目前狀態加上後端依權限算出的可切換狀態（沒有編輯權限時只剩目前狀態，下拉會停用）。
const statusOptions = computed(() => {
  const project = props.project;
  if (!project) return [];
  return PROJECT_STATUSES.filter((item) => item.value === project.status || project.nextStatuses.includes(item.value)).map((item) => ({ value: item.value, label: item.label }));
});
// 沒選過就是目前狀態：下拉永遠以專案現況為預設值，不依賴開啟時的重設時機。
const selectedStatus = computed({
  get: () => form.status || props.project?.status || undefined,
  set: (value) => {
    form.status = value ?? '';
  },
});
const statusChanged = computed(() => isEdit.value && !!selectedStatus.value && selectedStatus.value !== props.project?.status);
// 讓使用者在儲存前就知道這次改狀態會不會動到實際完成日。
const statusHint = computed(() => {
  if (!statusChanged.value || !props.project) return '';
  const wasDone = COMPLETION_STATUSES.includes(props.project.status);
  const willBeDone = COMPLETION_STATUSES.includes(selectedStatus.value ?? '');
  if (!wasDone && willBeDone) return '儲存後，實際完成日會記為今天';
  if (wasDone && !willBeDone) return '改回未完工的狀態，實際完成日會清空';
  return '';
});
const displayDate = (value: string | null | undefined) => (value ? value.replaceAll('-', '/') : '—');

watch(
  () => props.open,
  (open) => {
    if (!open) return;
    const project = props.project;
    Object.assign(form, {
      name: project?.name ?? '',
      clientId: project?.client.id ?? props.defaultClientId,
      departmentId: project ? project.departmentId ?? undefined : me.value?.scope.departmentId ?? undefined,
      ownerUserId: project?.owner.id ?? me.value?.user.id,
      endDate: project?.endDate ? dayjs(project.endDate) : undefined,
      expectedAmount: project?.expectedAmount ?? null,
      contractAmount: project?.contractAmount ?? null,
      contractTotal: project?.contractTotal ?? null,
      description: project?.description ?? '',
      status: project?.status ?? '',
      statusReason: '',
    });
    members.value = [];
  },
);

async function save() {
  if (!form.name.trim() || !form.clientId) {
    message.warning('請輸入專案名稱並選擇客戶');
    return;
  }
  if (statusChanged.value && selectedStatus.value === 'lost' && !form.statusReason.trim()) {
    message.warning('改成未成案請填寫原因');
    return;
  }
  saving.value = true;
  try {
    const body = {
      name: form.name,
      clientId: form.clientId,
      departmentId: form.departmentId,
      ownerUserId: form.ownerUserId,
      endDate: form.endDate ? form.endDate.format('YYYY-MM-DD') : null,
      expectedAmount: form.expectedAmount,
      contractAmount: form.contractAmount,
      contractTotal: form.contractTotal,
      description: form.description,
      // 負責人不用列為成員（中途換了負責人時，排除掉已在清單裡的他）。
      members: isEdit.value ? undefined : members.value.filter((member) => member.userId && member.userId !== form.ownerUserId),
    };
    let id = props.project?.id;
    if (isEdit.value) await updateProjectApi(id!, body);
    else id = (await createProjectApi(body)).id;
    if (statusChanged.value) {
      try {
        await changeProjectStatusApi(id!, selectedStatus.value!, form.statusReason.trim() || undefined);
      } catch (error) {
        // 專案資料已經存好，只有狀態沒改成：關閉並重新載入，讓使用者看到實際狀態再重試。
        message.error(`專案資料已儲存，但狀態變更失敗：${(error as Error).message}`);
        emit('saved', id!);
        emit('close');
        return;
      }
    }
    message.success(isEdit.value ? '專案已更新' : '專案已建立');
    emit('saved', id!);
    emit('close');
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    saving.value = false;
  }
}

const moneyFormatter = (value: number | string) => `${value}`.replace(/\B(?=(\d{3})+(?!\d))/g, ',');
const moneyParser = (value: string) => value.replace(/,/g, '');
</script>

<template>
  <a-modal :open="open" :width="880" :title="isEdit ? `編輯專案 ${project?.projectNo}` : '新增專案'" :confirm-loading="saving" ok-text="儲存" @ok="save" @cancel="emit('close')">
    <a-form layout="vertical">
      <a-row :gutter="16">
        <a-col :xs="24" :md="12">
          <a-form-item label="專案名稱" required><a-input v-model:value="form.name" :maxlength="200" /></a-form-item>
        </a-col>
        <a-col :xs="24" :md="12">
          <a-form-item label="客戶" required>
            <ClientSelect v-model:value="form.clientId" :initial-label="project ? `${project.client.code} ${project.client.name}` : undefined" active-only />
          </a-form-item>
        </a-col>
        <a-col :xs="24" :md="12">
          <a-form-item label="所屬部門" extra="決定部門主管是否看得到此專案"><a-tree-select v-model:value="form.departmentId" :tree-data="departmentTree" tree-default-expand-all /></a-form-item>
        </a-col>
        <a-col :xs="24" :md="12">
          <a-form-item label="負責人"><UserSelect v-model:value="form.ownerUserId" /></a-form-item>
        </a-col>
        <template v-if="isEdit">
          <a-col :xs="24" :md="12">
            <a-form-item label="專案狀態" :extra="statusHint || `變更為${completionStatusText}時，會帶出實際完成日`">
              <a-select v-model:value="selectedStatus" :options="statusOptions" :disabled="statusOptions.length <= 1" />
            </a-form-item>
          </a-col>
          <a-col v-if="statusChanged && selectedStatus === 'lost'" :xs="24" :md="12">
            <a-form-item label="未成案原因" required><a-input v-model:value="form.statusReason" :maxlength="500" placeholder="請填寫原因" /></a-form-item>
          </a-col>
        </template>
      </a-row>

      <section class="form-section">
        <h4 class="section-title">時程</h4>
        <a-row :gutter="16">
          <a-col :xs="24" :sm="12" :md="6">
            <a-form-item label="下單日期" :extra="orderDateHint"><div class="readonly-field">{{ displayDate(orderDate) }}</div></a-form-item>
          </a-col>
          <a-col :xs="24" :sm="12" :md="6">
            <a-form-item label="完工期限" extra="依下單日期與預計完成日計算"><div class="readonly-field">{{ durationText }}</div></a-form-item>
          </a-col>
          <a-col :xs="24" :sm="12" :md="6">
            <a-form-item label="預計完成日" extra="工期的結束日；起點為下單日期">
              <a-date-picker v-model:value="form.endDate" :disabled-date="disabledEndDate" format="YYYY/MM/DD" style="width: 100%" />
            </a-form-item>
          </a-col>
          <a-col :xs="24" :sm="12" :md="6">
            <a-form-item label="實際完成日" :extra="`變更為${completionStatusText}時自動帶入`">
              <div class="readonly-field">{{ displayDate(schedule?.completedOn) }}</div>
            </a-form-item>
          </a-col>
        </a-row>
      </section>

      <section class="form-section">
        <h4 class="section-title">金額</h4>
        <a-row :gutter="16">
          <a-col :xs="24" :sm="12" :md="6">
            <a-form-item label="預估金額（未稅）">
              <a-input-number v-model:value="form.expectedAmount" :min="0" :precision="0" :formatter="moneyFormatter" :parser="moneyParser" style="width: 100%" />
            </a-form-item>
          </a-col>
          <template v-if="isEdit">
            <a-col :xs="24" :sm="12" :md="6">
              <a-form-item label="報價單金額（未稅）" extra="已接受報價單的合計，接受後自動帶入，也可手動調整">
                <a-input-number v-model:value="form.contractAmount" :min="0" :precision="0" :formatter="moneyFormatter" :parser="moneyParser" style="width: 100%" />
              </a-form-item>
            </a-col>
            <a-col :xs="24" :sm="12" :md="6">
              <a-form-item label="報價單金額（含稅）">
                <a-input-number v-model:value="form.contractTotal" :min="0" :precision="0" :formatter="moneyFormatter" :parser="moneyParser" style="width: 100%" />
              </a-form-item>
            </a-col>
          </template>
        </a-row>
      </section>

      <section class="form-section">
        <a-form-item label="說明"><a-textarea v-model:value="form.description" :rows="3" /></a-form-item>
      </section>

      <template v-if="!isEdit && canAssignMembers">
        <a-divider orientation="left" plain>專案成員（負責人不用加入）</a-divider>
        <div v-for="(member, index) in members" :key="member.userId" class="member-row">
          <span class="member-name">{{ member.displayName }}<span v-if="member.departmentName" class="member-dept">（{{ member.departmentName }}）</span></span>
          <a-select v-model:value="member.projectRole" :options="projectRoleOptions" />
          <a-button type="text" danger @click="members.splice(index, 1)">移除</a-button>
        </div>
        <a-button type="dashed" block @click="pickerOpen = true">從名單選擇成員</a-button>
        <MemberPickerModal :open="pickerOpen" :exclude-ids="[form.ownerUserId, ...members.map((member) => member.userId)].filter((id): id is string => !!id)" @close="pickerOpen = false" @pick="addMembers" />
      </template>
    </a-form>
  </a-modal>
</template>

<style scoped>
.form-section {
  border-top: 1px solid #f0f0f0;
  padding-top: 16px;
}
.section-title {
  margin: 0 0 12px;
  font-size: 14px;
  font-weight: 600;
}
.readonly-field {
  min-height: 32px;
  padding: 4px 11px;
  line-height: 22px;
  border: 1px solid #f0f0f0;
  border-radius: 6px;
  background: #f5f5f5;
  color: rgba(0, 0, 0, 0.88);
}
.member-name {
  align-self: center;
}
.member-dept {
  color: #8c8c8c;
}
.member-row {
  display: grid;
  grid-template-columns: 1fr 120px auto;
  gap: 8px;
  margin-bottom: 8px;
}
</style>
