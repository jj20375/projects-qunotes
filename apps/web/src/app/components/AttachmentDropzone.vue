<script setup lang="ts">
/**
 * @component AttachmentDropzone
 * 出貨單與發票彈窗共用的「1 對多（1:N）拖曳與佇列上傳區」：
 * - 新增模式（沒有 ownerId）：將選取或拖入的多個檔案加入 pendingFiles 暫存佇列，顯示類型色標、大小與移除鈕，待單據儲存成功後依序上傳。
 * - 編輯模式（有 ownerId）：載入並列出既有附件（支援預覽、下載、刪除），同時允許在虛線框拖入或選取多個新檔案立即補傳。
 */
import { computed, ref, watch } from 'vue';
import dayjs from 'dayjs';
import { message, theme } from 'ant-design-vue';
import { CloudUploadOutlined, DeleteOutlined, DownloadOutlined, EyeOutlined } from '@ant-design/icons-vue';
import { withBasePath } from '@/shared/utils/base-path';
import {
  ACCEPTED_FILE_TYPES,
  deleteAttachmentApi,
  fileTypeBadge,
  formatFileSize,
  getDownloadUrlApi,
  isPreviewableContent,
  listAttachmentsApi,
  MAX_FILE_BYTES,
  uploadAttachment,
  type AttachmentOwner,
  type AttachmentRow,
} from '@/shared/services/document-service';

const props = withDefaults(
  defineProps<{
    ownerType: AttachmentOwner;
    /** 編輯模式時傳入既有單據 ID；新增模式為 null 或省略 */
    ownerId?: string | null;
    category?: string;
    pendingFiles?: File[];
  }>(),
  { ownerId: null, category: undefined, pendingFiles: () => [] },
);
const emit = defineEmits<{
  'update:pendingFiles': [files: File[]];
  changed: [];
}>();

const existing = ref<AttachmentRow[]>([]);
const access = ref({ canUpload: true, canDownload: true, canDelete: true });
const loading = ref(false);
const uploading = ref<{ name: string; percent: number; waiting: number } | null>(null);
let pendingCount = 0;
let queue: Promise<void> = Promise.resolve();

const isEditMode = computed(() => !!props.ownerId);

const { token } = theme.useToken();
const styleVars = computed(() => ({
  '--dz-border': token.value.colorBorder,
  '--dz-border-soft': token.value.colorBorderSecondary,
  '--dz-primary': token.value.colorPrimary,
  '--dz-primary-bg': `color-mix(in srgb, ${token.value.colorPrimary} 5%, ${token.value.colorBgContainer})`,
  '--dz-fill': token.value.colorFillQuaternary,
  '--dz-muted': token.value.colorTextSecondary,
}));

async function loadExisting() {
  if (!props.ownerId) {
    existing.value = [];
    return;
  }
  loading.value = true;
  try {
    const result = await listAttachmentsApi(props.ownerType, props.ownerId);
    existing.value = result.items;
    access.value = { canUpload: result.canUpload, canDownload: result.canDownload, canDelete: result.canDelete };
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    loading.value = false;
  }
}

watch(() => props.ownerId, loadExisting, { immediate: true });

async function sendImmediate(file: File, targetOwnerId: string) {
  uploading.value = { name: file.name, percent: 0, waiting: Math.max(pendingCount - 1, 0) };
  try {
    await uploadAttachment(props.ownerType, targetOwnerId, file, props.category, (percent) => {
      if (uploading.value) uploading.value = { ...uploading.value, percent };
    });
    message.success(`已上傳 ${file.name}`);
    await loadExisting();
    emit('changed');
  } catch (error) {
    message.error(`${file.name}：${(error as Error).message}`);
  } finally {
    pendingCount -= 1;
    if (pendingCount <= 0) {
      pendingCount = 0;
      uploading.value = null;
    }
  }
}

function handleBeforeUpload(file: File) {
  if (file.size > MAX_FILE_BYTES) {
    message.error(`${file.name} 超過 20 MB 上限，已略過`);
    return false;
  }
  if (props.ownerId) {
    const targetId = props.ownerId;
    pendingCount += 1;
    queue = queue.then(() => sendImmediate(file, targetId));
  } else {
    emit('update:pendingFiles', [...props.pendingFiles, file]);
  }
  return false;
}

function removeStaged(index: number) {
  const next = [...props.pendingFiles];
  next.splice(index, 1);
  emit('update:pendingFiles', next);
}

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

async function removeExisting(row: AttachmentRow) {
  try {
    await deleteAttachmentApi(row.id);
    await loadExisting();
    emit('changed');
  } catch (error) {
    message.error((error as Error).message);
  }
}
</script>

<template>
  <div class="dz-root" :style="styleVars">
    <a-upload-dragger
      v-if="!isEditMode || access.canUpload"
      :before-upload="handleBeforeUpload"
      :show-upload-list="false"
      :accept="ACCEPTED_FILE_TYPES"
      :disabled="!!uploading"
      multiple
      class="dz-dragger"
    >
      <div class="dz-inner">
        <CloudUploadOutlined class="dz-icon" />
        <div class="dz-title">點擊選擇檔案，或拖曳多個檔案到這裡</div>
        <div class="dz-hint">
          PDF、JPG、PNG、WebP、HEIC、Excel、Word，單檔 20 MB 以內（{{ isEditMode ? '選取後立即上傳' : '可選多個檔案，儲存後自動上傳' }}）
        </div>
      </div>
    </a-upload-dragger>

    <div v-if="uploading" class="dz-uploading">
      <div class="dz-uploading-text">
        正在上傳：{{ uploading.name }}<template v-if="uploading.waiting > 0">（尚有 {{ uploading.waiting }} 個等待中）</template>
      </div>
      <a-progress :percent="uploading.percent" size="small" status="active" />
    </div>

    <ul v-if="!isEditMode && pendingFiles.length" class="dz-list">
      <li v-for="(file, index) in pendingFiles" :key="`${file.name}-${index}`" class="dz-row">
        <span class="file-badge" :data-kind="fileTypeBadge(file.type, file.name).kind">
          {{ fileTypeBadge(file.type, file.name).label }}
        </span>
        <span class="dz-name" :title="file.name">{{ file.name }}</span>
        <span class="dz-meta">{{ formatFileSize(file.size) }} · 待上傳</span>
        <a-button type="text" size="small" danger aria-label="移除檔案" @click="removeStaged(index)">
          <DeleteOutlined />
        </a-button>
      </li>
    </ul>

    <a-spin v-if="isEditMode" :spinning="loading">
      <ul v-if="existing.length" class="dz-list">
        <li v-for="item in existing" :key="item.id" class="dz-row">
          <span class="file-badge" :data-kind="fileTypeBadge(item.contentType, item.fileName).kind">
            {{ fileTypeBadge(item.contentType, item.fileName).label }}
          </span>
          <a
            v-if="access.canDownload"
            class="dz-name"
            :title="item.fileName"
            @click="isPreviewableContent(item.contentType) ? preview(item) : download(item)"
          >
            {{ item.fileName }}
          </a>
          <span v-else class="dz-name" :title="item.fileName">{{ item.fileName }}</span>
          <span class="dz-meta">{{ formatFileSize(item.size) }} · {{ dayjs(item.createdAt).format('YYYY-MM-DD') }}</span>
          <div class="dz-actions">
            <a-tooltip v-if="access.canDownload && isPreviewableContent(item.contentType)" title="預覽">
              <a-button type="text" size="small" @click="preview(item)"><EyeOutlined /></a-button>
            </a-tooltip>
            <a-tooltip v-if="access.canDownload" title="下載">
              <a-button type="text" size="small" @click="download(item)"><DownloadOutlined /></a-button>
            </a-tooltip>
            <a-popconfirm v-if="access.canDelete" title="刪除這個附件？" @confirm="removeExisting(item)">
              <a-button type="text" size="small" danger><DeleteOutlined /></a-button>
            </a-popconfirm>
          </div>
        </li>
      </ul>
    </a-spin>
  </div>
</template>

<style scoped>
.dz-root {
  width: 100%;
}
.dz-inner {
  padding: 6px 8px;
}
.dz-icon {
  font-size: 26px;
  color: var(--dz-primary);
  margin-bottom: 6px;
}
.dz-title {
  color: var(--dz-primary);
  font-size: 13px;
  font-weight: 500;
}
.dz-hint {
  margin-top: 4px;
  color: var(--dz-muted);
  font-size: 12px;
}
.dz-uploading {
  margin-top: 8px;
}
.dz-uploading-text {
  font-size: 12px;
  color: var(--dz-muted);
}
.dz-list {
  list-style: none;
  margin: 10px 0 0;
  padding: 0;
  border: 1px solid var(--dz-border-soft);
  border-radius: 8px;
  background: var(--dz-fill);
}
.dz-row {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 7px 10px;
  border-bottom: 1px solid var(--dz-border-soft);
  font-size: 13px;
}
.dz-row:last-child {
  border-bottom: none;
}
.dz-name {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.dz-meta {
  flex: none;
  color: var(--dz-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
.dz-actions {
  display: inline-flex;
  align-items: center;
  flex: none;
}
.file-badge {
  flex: none;
  display: inline-block;
  padding: 0 4px;
  border-radius: 3px;
  font-size: 10px;
  font-weight: 700;
  line-height: 16px;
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
</style>
