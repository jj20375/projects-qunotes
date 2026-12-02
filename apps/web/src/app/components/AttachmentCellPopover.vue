<script setup lang="ts">
/**
 * @component AttachmentCellPopover
 * 表格儲存格專用的「1 對多（1:N）附件顯示與管理浮層」：
 * - 0 個附件：有寫入權時顯示輕量「+ 上傳」按鈕，點擊即可在浮層多檔補傳；唯讀顯示「—」。
 * - 1 個附件：顯示檔案類型色標、截斷檔名與快速下載鈕，並附展開箭頭開啟管理浮層（刪除或補傳第 2 個檔）。
 * - 2 個以上附件：維持單列高度，顯示首筆色標、檔名與「+N」數量徽章；點擊開啟浮層完整列出全部檔案（預覽、下載、刪除、多檔補傳）。
 */
import { computed, ref } from 'vue';
import dayjs from 'dayjs';
import { message, theme } from 'ant-design-vue';
import { DeleteOutlined, DownloadOutlined, DownOutlined, EyeOutlined, PlusOutlined } from '@ant-design/icons-vue';
import { withBasePath } from '@/shared/utils/base-path';
import {
  ACCEPTED_FILE_TYPES,
  deleteAttachmentApi,
  fileTypeBadge,
  formatFileSize,
  getDownloadUrlApi,
  isPreviewableContent,
  MAX_FILE_BYTES,
  uploadAttachment,
  type AttachmentOwner,
  type AttachmentRow,
} from '@/shared/services/document-service';

const props = defineProps<{
  ownerType: AttachmentOwner;
  ownerId: string;
  attachments: AttachmentRow[];
  canUpload: boolean;
  canDownload: boolean;
  category?: string;
}>();
const emit = defineEmits<{ changed: [] }>();

const open = ref(false);
const uploading = ref<{ name: string; percent: number; waiting: number } | null>(null);
const deletingId = ref<string | null>(null);
let pending = 0;
let queue: Promise<void> = Promise.resolve();

const first = computed(() => props.attachments[0] ?? null);
const extraCount = computed(() => Math.max(props.attachments.length - 1, 0));

const { token } = theme.useToken();
const styleVars = computed(() => ({
  '--ac-border': token.value.colorBorderSecondary,
  '--ac-bg': token.value.colorBgContainer,
  '--ac-fill': token.value.colorFillQuaternary,
  '--ac-primary': token.value.colorPrimary,
  '--ac-primary-bg': `color-mix(in srgb, ${token.value.colorPrimary} 10%, ${token.value.colorBgContainer})`,
  '--ac-muted': token.value.colorTextSecondary,
}));

// 先在點擊當下同步開新分頁，避免非同步取回簽章網址後被瀏覽器彈窗攔截。
async function preview(row: AttachmentRow) {
  const tab = window.open('about:blank', '_blank');
  try {
    const url = withBasePath((await getDownloadUrlApi(row.id, true)).url);
    if (tab) tab.location.href = url;
    else window.location.assign(url);
  } catch (error) {
    tab?.close();
    message.error((error as Error).message);
  }
}

async function download(row: AttachmentRow) {
  try {
    window.location.assign(withBasePath((await getDownloadUrlApi(row.id, false)).url));
  } catch (error) {
    message.error((error as Error).message);
  }
}

function openPrimary(row: AttachmentRow) {
  if (!props.canDownload) return;
  if (isPreviewableContent(row.contentType)) void preview(row);
  else void download(row);
}

async function sendFile(file: File) {
  uploading.value = { name: file.name, percent: 0, waiting: Math.max(pending - 1, 0) };
  try {
    await uploadAttachment(props.ownerType, props.ownerId, file, props.category, (percent) => {
      if (uploading.value) uploading.value = { ...uploading.value, percent };
    });
    message.success(`已上傳 ${file.name}`);
    emit('changed');
  } catch (error) {
    message.error(`${file.name}：${(error as Error).message}`);
  } finally {
    pending -= 1;
    if (pending <= 0) {
      pending = 0;
      uploading.value = null;
    }
  }
}

function beforeUpload(file: File) {
  if (file.size > MAX_FILE_BYTES) {
    message.error(`${file.name} 超過 20 MB，已略過`);
    return false;
  }
  pending += 1;
  queue = queue.then(() => sendFile(file));
  return false;
}

async function removeFile(row: AttachmentRow) {
  deletingId.value = row.id;
  try {
    await deleteAttachmentApi(row.id);
    message.success(`已刪除 ${row.fileName}`);
    emit('changed');
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    deletingId.value = null;
  }
}
</script>

<template>
  <div class="ac-wrap" :style="styleVars">
    <span v-if="!attachments.length && !canUpload" class="ac-empty">—</span>

    <a-popover v-else v-model:open="open" trigger="click" placement="bottomRight">
      <template #title>
        <div class="ac-pop-head">
          <span>附件管理（共 {{ attachments.length }} 個檔案）</span>
        </div>
      </template>
      <template #content>
        <div class="ac-pop-body" :style="styleVars">
          <div v-if="!attachments.length" class="ac-pop-empty">尚未上傳任何附件</div>
          <ul v-else class="ac-list">
            <li v-for="item in attachments" :key="item.id" class="ac-item">
              <span class="file-badge" :data-kind="fileTypeBadge(item.contentType, item.fileName).kind">
                {{ fileTypeBadge(item.contentType, item.fileName).label }}
              </span>
              <div class="ac-item-main">
                <a v-if="canDownload" class="ac-item-name" :title="item.fileName" @click="openPrimary(item)">{{ item.fileName }}</a>
                <span v-else class="ac-item-name" :title="item.fileName">{{ item.fileName }}</span>
                <div class="ac-item-meta">
                  {{ formatFileSize(item.size) }}
                  <template v-if="item.createdBy"> · {{ item.createdBy }}</template>
                  · {{ dayjs(item.createdAt).format('YYYY-MM-DD HH:mm') }}
                </div>
              </div>
              <div class="ac-item-actions">
                <a-tooltip v-if="canDownload && isPreviewableContent(item.contentType)" title="線上預覽">
                  <a-button type="text" size="small" aria-label="預覽" @click="preview(item)"><EyeOutlined /></a-button>
                </a-tooltip>
                <a-tooltip v-if="canDownload" title="下載檔案">
                  <a-button type="text" size="small" aria-label="下載" @click="download(item)"><DownloadOutlined /></a-button>
                </a-tooltip>
                <a-popconfirm v-if="canUpload" title="確定刪除這個附件？" ok-text="刪除" cancel-text="取消" @confirm="removeFile(item)">
                  <a-button type="text" size="small" danger :loading="deletingId === item.id" aria-label="刪除"><DeleteOutlined /></a-button>
                </a-popconfirm>
              </div>
            </li>
          </ul>

          <div v-if="canUpload" class="ac-pop-upload">
            <a-upload :before-upload="beforeUpload" :show-upload-list="false" :accept="ACCEPTED_FILE_TYPES" :disabled="!!uploading" multiple>
              <a-button size="small" type="dashed" block :loading="!!uploading">
                <PlusOutlined /> 新增附件（支援多選）
              </a-button>
            </a-upload>
            <div v-if="uploading" class="ac-progress">
              <div class="ac-progress-label">
                {{ uploading.name }}<template v-if="uploading.waiting > 0">（尚有 {{ uploading.waiting }} 個排隊中）</template>
              </div>
              <a-progress :percent="uploading.percent" size="small" status="active" />
            </div>
          </div>
        </div>
      </template>

      <button v-if="!attachments.length" type="button" class="ac-upload-pill" title="上傳附件">
        <PlusOutlined /> 上傳
      </button>

      <div v-else-if="attachments.length === 1 && first" class="ac-single" @click.stop>
        <a-tooltip :title="`${first.fileName}（${formatFileSize(first.size)}）`">
          <button
            type="button"
            class="ac-file-btn"
            :disabled="!canDownload"
            @click="canDownload ? openPrimary(first) : (open = true)"
          >
            <span class="file-badge" :data-kind="fileTypeBadge(first.contentType, first.fileName).kind">
              {{ fileTypeBadge(first.contentType, first.fileName).label }}
            </span>
            <span class="ac-name">{{ first.fileName }}</span>
          </button>
        </a-tooltip>
        <a-tooltip v-if="canDownload" title="下載附件">
          <button type="button" class="ac-icon-btn" aria-label="下載附件" @click="download(first)">
            <DownloadOutlined />
          </button>
        </a-tooltip>
        <a-tooltip :title="canUpload ? '管理或新增更多附件' : '查看附件詳情'">
          <button type="button" class="ac-icon-btn" aria-label="展開附件清單" @click="open = !open">
            <DownOutlined class="ac-caret" />
          </button>
        </a-tooltip>
      </div>

      <a-tooltip v-else-if="first" :title="`共 ${attachments.length} 個附件，點擊檢視與下載`">
        <button type="button" class="ac-multi-pill">
          <span class="file-badge" :data-kind="fileTypeBadge(first.contentType, first.fileName).kind">
            {{ fileTypeBadge(first.contentType, first.fileName).label }}
          </span>
          <span class="ac-name">{{ first.fileName }}</span>
          <span class="ac-more">+{{ extraCount }}</span>
        </button>
      </a-tooltip>
    </a-popover>
  </div>
</template>

<style scoped>
.ac-wrap {
  display: inline-flex;
  align-items: center;
  max-width: 100%;
}
.ac-empty {
  color: var(--ac-muted);
}
.ac-upload-pill {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 2px 8px;
  border: 1px dashed var(--ac-border);
  border-radius: 6px;
  background: transparent;
  color: var(--ac-muted);
  font-size: 12px;
  cursor: pointer;
  white-space: nowrap;
}
.ac-upload-pill:hover {
  border-color: var(--ac-primary);
  color: var(--ac-primary);
}
.ac-single {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  max-width: 100%;
}
.ac-file-btn,
.ac-multi-pill {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 2px 6px;
  border: 1px solid var(--ac-border);
  border-radius: 6px;
  background: var(--ac-fill);
  color: inherit;
  font-size: 12px;
  cursor: pointer;
  max-width: 155px;
}
.ac-file-btn:hover:not(:disabled),
.ac-multi-pill:hover {
  border-color: var(--ac-primary);
  background: var(--ac-primary-bg);
}
.ac-file-btn:disabled {
  cursor: default;
}
.ac-name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  max-width: 84px;
}
.ac-more {
  flex: none;
  padding: 0 5px;
  border-radius: 999px;
  background: var(--ac-primary);
  color: #fff;
  font-size: 11px;
  font-weight: 600;
  line-height: 18px;
}
.ac-icon-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 22px;
  height: 22px;
  padding: 0;
  border: none;
  border-radius: 4px;
  background: transparent;
  color: var(--ac-muted);
  cursor: pointer;
}
.ac-icon-btn:hover {
  background: var(--ac-fill);
  color: var(--ac-primary);
}
.ac-caret {
  font-size: 10px;
}
.file-badge {
  flex: none;
  display: inline-block;
  padding: 0 4px;
  border-radius: 3px;
  font-size: 10px;
  font-weight: 700;
  line-height: 16px;
  letter-spacing: 0.2px;
}
.file-badge[data-kind='pdf'] {
  background: #fff1f0;
  color: #cf1322;
  border: 1px solid #ffa39e;
}
.file-badge[data-kind='img'] {
  background: #e6f4ff;
  color: #0958d9;
  border: 1px solid #91caff;
}
.file-badge[data-kind='xls'] {
  background: #f6ffed;
  color: #389e0d;
  border: 1px solid #b7eb8f;
}
.file-badge[data-kind='doc'] {
  background: #f0f5ff;
  color: #1d39c4;
  border: 1px solid #adc6ff;
}
.file-badge[data-kind='file'] {
  background: #f5f5f5;
  color: #595959;
  border: 1px solid #d9d9d9;
}
.ac-pop-head {
  font-size: 13px;
  font-weight: 600;
}
.ac-pop-body {
  width: 340px;
}
.ac-pop-empty {
  padding: 12px 0;
  text-align: center;
  color: var(--ac-muted);
  font-size: 12px;
}
.ac-list {
  list-style: none;
  margin: 0;
  padding: 0;
  max-height: 240px;
  overflow-y: auto;
}
.ac-item {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 7px 0;
  border-bottom: 1px solid var(--ac-border);
}
.ac-item:last-child {
  border-bottom: none;
}
.ac-item-main {
  flex: 1;
  min-width: 0;
}
.ac-item-name {
  display: block;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-size: 13px;
}
.ac-item-meta {
  color: var(--ac-muted);
  font-size: 11px;
}
.ac-item-actions {
  display: inline-flex;
  align-items: center;
  flex: none;
}
.ac-pop-upload {
  margin-top: 8px;
  padding-top: 8px;
  border-top: 1px solid var(--ac-border);
}
.ac-progress {
  margin-top: 6px;
}
.ac-progress-label {
  font-size: 11px;
  color: var(--ac-muted);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
</style>
