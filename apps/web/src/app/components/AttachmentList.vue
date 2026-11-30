<script setup lang="ts">
/**
 * @component AttachmentList
 * 附件清單：上傳（含進度）、預覽／下載、刪除。可否上傳、下載、刪除由 API 依所屬對象的權限回傳。
 * 下載連結由 API 簽發、幾分鐘內有效，因此每次點擊才向 API 取一次。
 */
import { ref, watch } from 'vue';
import { message } from 'ant-design-vue';
import { withBasePath } from '@/shared/utils/base-path';
import dayjs from 'dayjs';
import {
  ACCEPTED_FILE_TYPES,
  deleteAttachmentApi,
  formatFileSize,
  getDownloadUrlApi,
  listAttachmentsApi,
  MAX_FILE_BYTES,
  uploadAttachment,
  type AttachmentOwner,
  type AttachmentRow,
} from '@/shared/services/document-service';

const props = defineProps<{ ownerType: AttachmentOwner; ownerId: string; category?: string }>();
const emit = defineEmits<{ changed: [] }>();

const items = ref<AttachmentRow[]>([]);
const can = ref({ canUpload: false, canDownload: false, canDelete: false });
const loading = ref(false);
const uploading = ref<{ name: string; percent: number; waiting: number } | null>(null);
// 一次選多個檔案時依序上傳：同時送出會讓進度條互相覆蓋，也不容易判斷哪個檔案失敗。
let pending = 0;
let queue: Promise<void> = Promise.resolve();

async function load() {
  loading.value = true;
  try {
    const result = await listAttachmentsApi(props.ownerType, props.ownerId);
    items.value = result.items;
    can.value = result;
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    loading.value = false;
  }
}

watch(() => props.ownerId, load, { immediate: true });

async function send(file: File) {
  uploading.value = { name: file.name, percent: 0, waiting: pending - 1 };
  try {
    await uploadAttachment(props.ownerType, props.ownerId, file, props.category, (percent) => {
      if (uploading.value) uploading.value = { ...uploading.value, percent };
    });
    message.success(`已上傳 ${file.name}`);
    await load();
    emit('changed');
  } catch (error) {
    message.error(`${file.name}：${(error as Error).message}`);
  } finally {
    pending -= 1;
    if (pending === 0) uploading.value = null;
  }
}

function beforeUpload(file: File) {
  if (file.size > MAX_FILE_BYTES) {
    message.error(`${file.name} 超過 20 MB，已略過`);
    return false;
  }
  pending += 1;
  queue = queue.then(() => send(file));
  return false;
}

const previewable = (row: AttachmentRow) => row.contentType === 'application/pdf' || /^image\/(png|jpeg|webp)$/.test(row.contentType);

/** 先在點擊當下開新分頁（避免被瀏覽器當成彈出視窗擋掉），取得簽章連結後再導過去。 */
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

/** 強制下載：連結帶 Content-Disposition attachment，直接在目前頁面導向即可，不會離開頁面也不用另開分頁。 */
async function download(row: AttachmentRow) {
  try {
    window.location.assign(withBasePath((await getDownloadUrlApi(row.id, false)).url));
  } catch (error) {
    message.error((error as Error).message);
  }
}

/** 標題連結：能預覽的檔案開新分頁預覽，其他直接下載。 */
const openTitle = (row: AttachmentRow) => (previewable(row) ? preview(row) : download(row));

async function remove(row: AttachmentRow) {
  try {
    await deleteAttachmentApi(row.id);
    await load();
    emit('changed');
  } catch (error) {
    message.error((error as Error).message);
  }
}
</script>

<template>
  <div class="attachments">
    <a-list size="small" :loading="loading" :data-source="items" :locale="{ emptyText: '沒有附件' }">
      <template #renderItem="{ item }">
        <a-list-item>
          <a-list-item-meta>
            <template #title>
              <a v-if="can.canDownload" @click="openTitle(item)">{{ item.fileName }}</a>
              <span v-else>{{ item.fileName }}</span>
            </template>
            <template #description>
              {{ formatFileSize(item.size) }} · {{ item.createdBy }} · {{ dayjs(item.createdAt).format('YYYY-MM-DD HH:mm') }}
              <template v-if="item.category"> · {{ item.category }}</template>
            </template>
          </a-list-item-meta>
          <template #actions>
            <a-button v-if="can.canDownload && previewable(item)" type="link" size="small" @click="preview(item)">預覽</a-button>
            <a-button v-if="can.canDownload" type="link" size="small" @click="download(item)">下載</a-button>
            <a-popconfirm v-if="can.canDelete" title="刪除這個附件？" @confirm="remove(item)">
              <a-button type="link" size="small" danger>刪除</a-button>
            </a-popconfirm>
          </template>
        </a-list-item>
      </template>
    </a-list>
    <div v-if="can.canUpload" class="upload">
      <a-upload :before-upload="beforeUpload" :show-upload-list="false" :accept="ACCEPTED_FILE_TYPES" :disabled="!!uploading" multiple>
        <a-button :loading="!!uploading">上傳附件</a-button>
      </a-upload>
      <span class="hint">可一次選多個檔案；PDF、圖片、Excel、Word，單檔 20 MB 以內</span>
      <template v-if="uploading">
        <span class="hint">{{ uploading.name }}<template v-if="uploading.waiting > 0">（還有 {{ uploading.waiting }} 個等待上傳）</template></span>
        <a-progress :percent="uploading.percent" size="small" :status="uploading.percent < 100 ? 'active' : 'normal'" class="progress" />
      </template>
    </div>
  </div>
</template>

<style scoped>
.upload {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
  margin-top: 8px;
}
.hint {
  color: #999;
  font-size: 12px;
}
.progress {
  width: 200px;
  margin: 0;
}
</style>
