<script setup lang="ts">
/**
 * @component ProjectFollowUpFormModal
 * 新增／編輯一筆跟進紀錄。主旨寫約好要做的事，紀錄只有一個時間點：行程日期與時間（都選填，時間要先有日期；記錄時間由系統自動帶入）。
 * 有行程日期就是待辦（待處理，到期提醒，直到標為完成）；沒有日期只是單純記錄，不提醒。
 * 新增時列出這個專案目前的待處理事項（逾期、今天到期的會標示），可以順便勾選標為已完成（與新紀錄同一個交易）。
 * 對象可從專案客戶的聯絡人選（由後端依關鍵字搜尋），也可直接輸入姓名。
 * 前端檢查只是提示，最終以 API 的驗證為準。
 */
import { computed, reactive, ref, watch } from 'vue';
import dayjs, { type Dayjs } from 'dayjs';
import { message } from 'ant-design-vue';
import {
  createFollowUpApi,
  FOLLOW_UP_TYPES,
  followUpWhen,
  listFollowUpContactsApi,
  updateFollowUpApi,
  type FollowUp,
  type FollowUpInput,
  type FollowUpProjectState,
  type FollowUpType,
} from '@/shared/services/followup-service';
import ReminderTag from '@/app/components/ReminderTag.vue';
import { followUpTag } from '@/shared/utils/project-overview';

const props = defineProps<{ open: boolean; projectId: string; record: FollowUp | null; pending: FollowUp[] }>();
const emit = defineEmits<{ close: []; saved: [state: FollowUpProjectState] }>();

const form = reactive({
  type: 'call' as FollowUpType,
  contactId: null as string | null,
  contactName: '' as string | undefined,
  summary: '',
  content: '',
  nextFollowUpOn: null as Dayjs | null,
  nextFollowUpTime: null as Dayjs | null,
  completeIds: [] as string[],
});
const saving = ref(false);
const contactOptions = ref<{ value: string; label: string; contactId: string; name: string }[]>([]);
// 只看不帶關鍵字的那次查詢：打字查不到不代表客戶沒有聯絡人。
const noContacts = ref(false);
const quickNext = [
  { label: '明天', days: 1 },
  { label: '3 天後', days: 3 },
  { label: '下週', days: 7 },
  { label: '2 週後', days: 14 },
];
let contactTimer: ReturnType<typeof setTimeout> | undefined;

watch(
  () => props.open,
  (open) => {
    if (!open) return;
    const row = props.record;
    Object.assign(form, {
      type: row?.type ?? 'call',
      contactId: row?.contactId ?? null,
      contactName: row?.contactName ?? '',
      summary: row?.summary ?? '',
      content: row?.content ?? '',
      nextFollowUpOn: row?.nextFollowUpOn ? dayjs(row.nextFollowUpOn) : null,
      nextFollowUpTime: row?.nextFollowUpTime ? timeOf(row.nextFollowUpTime) : null,
      completeIds: [],
    });
    noContacts.value = false;
    searchContacts('');
  }
);

// 時間選擇器要 Dayjs；只取時分，日期部分不會送出。
function timeOf(value: string) {
  const [hour, minute] = value.split(':').map(Number);
  return dayjs().hour(hour).minute(minute).second(0);
}

// 時間掛在日期底下：清掉日期時一起清掉，避免送出沒有日期的時間。
watch(
  () => form.nextFollowUpOn,
  (date) => {
    if (!date) form.nextFollowUpTime = null;
  }
);

// 聯絡人由後端依關鍵字查詢，不在前端過濾整份名單。
function searchContacts(keyword: string) {
  clearTimeout(contactTimer);
  contactTimer = setTimeout(async () => {
    try {
      const contacts = await listFollowUpContactsApi(props.projectId, keyword);
      // 選單以 value 對應選項，同名聯絡人若用姓名當 value 會選到另一位，所以 value 用 ID，選取後再把姓名寫回輸入框。
      contactOptions.value = contacts.map((contact) => ({
        value: contact.id,
        label: contact.title ? `${contact.name}（${contact.title}）` : contact.name,
        contactId: contact.id,
        name: contact.name,
      }));
      if (!keyword) noContacts.value = contacts.length === 0;
    } catch {
      contactOptions.value = [];
    }
  }, 250);
}

// 自己輸入的姓名就不是聯絡人；只有從選單選到的才帶 contactId。
function onContactSearch(keyword: string) {
  form.contactId = null;
  searchContacts(keyword);
}

// 選取時 v-model 會先收到 value（聯絡人 ID），這裡接著改成姓名。
function onContactSelect(_value: unknown, option: unknown) {
  const selected = option as { contactId: string; name: string };
  form.contactId = selected.contactId;
  form.contactName = selected.name;
}

function onContactChange(value: unknown) {
  if (!value) form.contactId = null;
}

function setNext(days: number) {
  form.nextFollowUpOn = dayjs().add(days, 'day');
}

// 只是防止選錯：新的約定不會在今天以前；編輯舊紀錄時原本的日期仍可保留。API 不限制。
function disabledNext(day: Dayjs) {
  if (props.record?.nextFollowUpOn && day.isSame(props.record.nextFollowUpOn, 'day')) return false;
  return day.isBefore(dayjs(), 'day');
}

// 只有新增時才能順便完成別筆；編輯自己這筆時它本身不在選項裡，也不會出現。
const completable = computed(() => (props.record ? [] : props.pending));

// 只標示需要注意的：逾期與今天到期；其他待辦不加標籤，避免一排都是標籤。
function dueTag(item: FollowUp) {
  const tag = followUpTag(item.nextFollowUpOn, '');
  return tag.variant === 'overdue' || tag.variant === 'today' ? tag : null;
}

async function save() {
  if (!form.summary.trim()) {
    message.warning('請輸入主旨');
    return;
  }
  saving.value = true;
  try {
    const input: FollowUpInput = {
      type: form.type,
      contactId: form.contactId,
      contactName: (form.contactName ?? '').trim() || null,
      summary: form.summary.trim(),
      content: form.content.trim() || null,
      nextFollowUpOn: form.nextFollowUpOn?.format('YYYY-MM-DD') ?? null,
      nextFollowUpTime: form.nextFollowUpOn && form.nextFollowUpTime ? form.nextFollowUpTime.format('HH:mm') : null,
      ...(props.record || form.completeIds.length === 0 ? {} : { completeIds: form.completeIds }),
    };
    const result = props.record ? await updateFollowUpApi(props.record.id, input) : await createFollowUpApi(props.projectId, input);
    message.success('跟進紀錄已儲存');
    emit('saved', result.project);
    emit('close');
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <a-modal :open="open" :title="record ? '編輯跟進紀錄' : '新增跟進紀錄'" :confirm-loading="saving" ok-text="儲存" width="600px" @ok="save" @cancel="emit('close')">
    <a-form layout="vertical">
      <a-form-item label="類型" required>
        <a-radio-group v-model:value="form.type" button-style="solid">
          <a-radio-button v-for="option in FOLLOW_UP_TYPES" :key="option.value" :value="option.value">{{ option.label }}</a-radio-button>
        </a-radio-group>
      </a-form-item>
      <a-row :gutter="12">
        <a-col :xs="24" :sm="12">
          <a-form-item label="行程日期" extra="日期、時間選填；有填日期會列為待辦並於到期提醒，沒填則是一般紀錄。">
            <div class="when">
              <a-date-picker v-model:value="form.nextFollowUpOn" :disabled-date="disabledNext" placeholder="選擇日期" class="when-date" />
              <a-time-picker v-model:value="form.nextFollowUpTime" format="HH:mm" :disabled="!form.nextFollowUpOn" placeholder="時間" class="when-time" />
            </div>
            <a-space wrap :size="4" class="quick">
              <a-button v-for="item in quickNext" :key="item.days" size="small" @click="setNext(item.days)">{{ item.label }}</a-button>
            </a-space>
          </a-form-item>
        </a-col>
        <a-col :xs="24" :sm="12">
          <a-form-item label="對象" :extra="noContacts ? '此客戶尚未建立聯絡人，可直接輸入姓名' : undefined">
            <a-auto-complete
              v-model:value="form.contactName"
              :options="contactOptions"
              :filter-option="false"
              allow-clear
              placeholder="選聯絡人或輸入姓名"
              @search="onContactSearch"
              @select="onContactSelect"
              @change="onContactChange"
            />
          </a-form-item>
        </a-col>
      </a-row>
      <a-form-item label="主旨" required>
        <a-input v-model:value="form.summary" :maxlength="200" show-count placeholder="約好要做的事，例如：寄修正版報價、到場會勘" />
      </a-form-item>
      <a-form-item label="內容">
        <a-textarea v-model:value="form.content" :maxlength="4000" show-count :auto-size="{ minRows: 3, maxRows: 10 }" placeholder="談話重點、客戶需求等細節" />
      </a-form-item>
      <div v-if="completable.length" class="complete-box">
        <div class="complete-title">順便標為已完成</div>
        <div class="complete-hint">勾選的待辦，會在儲存時一併標為已完成。</div>
        <a-checkbox-group v-model:value="form.completeIds" class="completable">
          <a-checkbox v-for="item in completable" :key="item.id" :value="item.id" class="complete-item">
            <span class="complete-when">{{ followUpWhen(item.nextFollowUpOn, item.nextFollowUpTime) }}</span>
            <span class="complete-summary">{{ item.summary }}</span>
            <ReminderTag v-if="dueTag(item)" :variant="dueTag(item)!.variant">{{ dueTag(item)!.text }}</ReminderTag>
          </a-checkbox>
        </a-checkbox-group>
      </div>
    </a-form>
  </a-modal>
</template>

<style scoped>
.when {
  display: flex;
  gap: 8px;
}
.when-date {
  flex: 3 1 0;
  min-width: 0;
}
.when-time {
  flex: 2 1 0;
  min-width: 0;
}
.quick {
  margin-top: 6px;
}
.complete-box {
  border: 1px solid #f0f0f0;
  border-radius: 8px;
  padding: 12px 14px;
}
.complete-title {
  font-weight: 500;
}
.complete-hint {
  margin: 2px 0 10px;
  font-size: 12px;
  color: #8c8c8c;
}
.completable {
  display: flex;
  flex-direction: column;
  gap: 8px;
  width: 100%;
}
.completable :deep(.ant-checkbox-wrapper) {
  margin-inline-start: 0;
}
/* 勾選框後面的文字拉滿整列：日期固定寬、主旨可伸縮、逾期標籤靠右。 */
.complete-item :deep(.ant-checkbox + span) {
  display: flex;
  align-items: center;
  gap: 12px;
  flex: 1;
  min-width: 0;
}
.complete-item {
  width: 100%;
}
.complete-when {
  flex: 0 0 132px;
  font-variant-numeric: tabular-nums;
  color: #595959;
}
.complete-summary {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
</style>
