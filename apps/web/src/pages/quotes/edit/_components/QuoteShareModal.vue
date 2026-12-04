<script setup lang="ts">
/**
 * @component QuoteShareModal
 * 報價單「客戶免登入線上檢視／簽回連結」管理視窗：
 * - 建立新連結（效期 1–90 天、選填存取驗證碼、是否開放線上簽回）
 * - 一次性顯示完整連結與一鍵複製按鈕
 * - 檢視每條連結的客戶開啟次數、最後檢視時間、簽核狀態與手寫簽名存證，並可即時撤銷
 */
import { computed, reactive, ref, watch } from 'vue';
import { message, Modal } from 'ant-design-vue';
import {
  createQuoteShareLinkApi,
  listQuoteShareLinksApi,
  revokeQuoteShareLinkApi,
  type QuoteShareLinkItem,
  type QuoteShareLinkListResponse,
  type QuoteShareLinkStatus,
} from '@/shared/services/quote-share-service';
import { formatDateTime } from '@/shared/types/business';
import { withBasePath } from '@/shared/utils/base-path';

const props = defineProps<{ open: boolean; quoteId: string; quoteStatus: string }>();
const emit = defineEmits<{ close: []; statusChanged: [] }>();

const loading = ref(false);
const creating = ref(false);
const data = ref<QuoteShareLinkListResponse | null>(null);
const createdLink = ref<{ url: string; pin: string; expiresAt: string } | null>(null);
const signaturePreview = ref<QuoteShareLinkItem | null>(null);

const form = reactive({
  expireDays: 14,
  pin: '',
  allowRespond: true,
  markAsSent: true,
});

const statusMeta: Record<QuoteShareLinkStatus, { label: string; color: string }> = {
  active: { label: '有效中', color: 'blue' },
  accepted: { label: '客戶已簽回', color: 'green' },
  rejected: { label: '客戶已婉拒', color: 'red' },
  expired: { label: '已逾期', color: 'default' },
  revoked: { label: '已撤銷', color: 'default' },
};

const showMarkAsSent = computed(() => props.quoteStatus === 'approved');

async function load() {
  if (!props.quoteId) return;
  loading.value = true;
  try {
    data.value = await listQuoteShareLinksApi(props.quoteId);
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    loading.value = false;
  }
}

watch(
  () => props.open,
  (isOpen) => {
    if (isOpen) {
      createdLink.value = null;
      load();
    }
  },
);

async function createLink() {
  creating.value = true;
  try {
    const pin = form.pin.trim();
    const res = await createQuoteShareLinkApi(props.quoteId, {
      expireDays: form.expireDays,
      pin: pin || undefined,
      allowRespond: form.allowRespond,
      markAsSent: showMarkAsSent.value ? form.markAsSent : false,
    });
    const fullUrl = `${window.location.origin}${withBasePath(res.path)}`;
    createdLink.value = { url: fullUrl, pin, expiresAt: res.expiresAt };
    form.pin = '';
    message.success('已產生客戶報價連結');
    if (res.autoMarkedSent) emit('statusChanged');
    await load();
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    creating.value = false;
  }
}

async function copyText(text: string, label: string) {
  try {
    await navigator.clipboard.writeText(text);
    message.success(`已複製${label}`);
  } catch {
    message.warning('瀏覽器無法自動複製，請手動選取文字複製');
  }
}

function copyMessageForClient() {
  if (!createdLink.value) return;
  const lines = [
    `您好，請點擊以下連結檢視報價單並線上確認簽回：`,
    createdLink.value.url,
    ...(createdLink.value.pin ? [`存取驗證碼：${createdLink.value.pin}`] : []),
    `有效期限至：${formatDateTime(createdLink.value.expiresAt)}`,
  ];
  copyText(lines.join('\n'), '完整給客戶的訊息');
}

function confirmRevoke(link: QuoteShareLinkItem) {
  Modal.confirm({
    title: `撤銷連結（${link.tokenPrefix}…）？`,
    content: '撤銷後客戶開啟此連結將立即顯示失效，無法檢視或簽回。',
    okType: 'danger',
    onOk: async () => {
      try {
        await revokeQuoteShareLinkApi(props.quoteId, link.id);
        message.success('已撤銷分享連結');
        await load();
      } catch (error) {
        message.error((error as Error).message);
      }
    },
  });
}
</script>

<template>
  <a-modal
    :open="open"
    title="客戶免登入報價檢視／簽回連結"
    width="760px"
    :footer="null"
    @cancel="emit('close')"
  >
    <a-space direction="vertical" :size="16" style="width: 100%">
      <a-alert
        v-if="createdLink"
        type="success"
        show-icon
        message="已產生專屬連結（基於資安，系統僅儲存雜湊，關閉視窗後無法再次查看原連結）"
      >
        <template #description>
          <div class="created-box">
            <a-input :value="createdLink.url" readonly />
            <a-space wrap style="margin-top: 8px">
              <a-button type="primary" size="small" @click="copyText(createdLink.url, '連結')">複製連結</a-button>
              <a-button size="small" @click="copyMessageForClient">複製給客戶的完整訊息</a-button>
              <a-button size="small" :href="createdLink.url" target="_blank" rel="noopener">新分頁預覽</a-button>
              <a-tag class="app-display-tag" v-if="createdLink.pin" color="orange">驗證碼：{{ createdLink.pin }}</a-tag>
            </a-space>
          </div>
        </template>
      </a-alert>

      <div v-if="data?.canCreate" class="create-panel">
        <div class="section-title">產生新連結</div>
        <a-form layout="vertical">
          <a-row :gutter="12">
            <a-col :xs="24" :sm="8">
              <a-form-item label="有效天數（1–90 天）">
                <a-input-number v-model:value="form.expireDays" :min="1" :max="90" style="width: 100%" />
              </a-form-item>
            </a-col>
            <a-col :xs="24" :sm="8">
              <a-form-item label="存取驗證碼（選填，4–12 碼英數）">
                <a-input v-model:value="form.pin" :maxlength="12" placeholder="留空表示免驗證碼" />
              </a-form-item>
            </a-col>
            <a-col :xs="24" :sm="8">
              <a-form-item label="客戶互動權限">
                <a-checkbox v-model:checked="form.allowRespond">允許客戶線上簽回／婉拒</a-checkbox>
              </a-form-item>
            </a-col>
          </a-row>
          <div class="create-footer">
            <a-checkbox v-if="showMarkAsSent" v-model:checked="form.markAsSent">
              同時將報價單標記為「已送出」
            </a-checkbox>
            <span v-else class="hint">公開頁面已自動隱藏所有成本與毛利欄位</span>
            <a-button type="primary" :loading="creating" @click="createLink">產生客戶連結</a-button>
          </div>
        </a-form>
      </div>
      <a-alert
        v-else-if="data && !data.canCreate"
        type="info"
        show-icon
        message="僅最新版本的「已核准」或「已送出」報價單可建立新的分享連結；下方保留歷史連結與簽核存證。"
      />

      <div>
        <div class="section-title">連結紀錄與客戶開啟／簽回狀態（{{ data?.items.length ?? 0 }}）</div>
        <a-spin :spinning="loading">
          <a-empty v-if="data && !data.items.length" description="尚未建立過客戶分享連結" :image-style="{ height: '48px' }" />
          <div v-else class="link-list">
            <div v-for="link in data?.items ?? []" :key="link.id" class="link-card">
              <div class="link-top">
                <a-space wrap :size="6">
                  <code class="prefix">{{ link.tokenPrefix }}…</code>
                  <a-tag class="app-display-tag" :color="statusMeta[link.status].color">{{ statusMeta[link.status].label }}</a-tag>
                  <a-tag class="app-display-tag" v-if="link.hasPin" color="gold">需驗證碼</a-tag>
                  <a-tag class="app-display-tag" v-if="!link.allowRespond" color="default">僅檢視</a-tag>
                </a-space>
                <a-space :size="6">
                  <a-button v-if="link.signatureDataUrl" size="small" @click="signaturePreview = link">查看簽名</a-button>
                  <a-button
                    v-if="data?.canRevoke && link.status === 'active'"
                    size="small"
                    danger
                    @click="confirmRevoke(link)"
                  >
                    撤銷
                  </a-button>
                </a-space>
              </div>
              <div class="link-meta">
                <span>建立：{{ formatDateTime(link.createdAt) }}（{{ link.createdByName }}）</span>
                <span>效期至：{{ formatDateTime(link.expiresAt) }}</span>
                <span>開啟：<strong>{{ link.viewCount }}</strong> 次{{ link.lastViewedAt ? `（最後 ${formatDateTime(link.lastViewedAt)}）` : '' }}</span>
              </div>
              <div v-if="link.respondedAction" class="response-box" :class="link.respondedAction">
                <div>
                  <strong>{{ link.respondedAction === 'accepted' ? '簽回接受' : '客戶婉拒' }}</strong>
                  · 簽核人：{{ link.responderName }}{{ link.responderTitle ? `（${link.responderTitle}）` : '' }}
                  · {{ formatDateTime(link.respondedAt) }}
                  <span v-if="link.responderIp" class="ip-tag">IP: {{ link.responderIp }}</span>
                </div>
                <div v-if="link.responderNote" class="resp-note">意見／備註：{{ link.responderNote }}</div>
              </div>
            </div>
          </div>
        </a-spin>
      </div>
    </a-space>

    <a-modal
      :open="!!signaturePreview"
      title="客戶手寫簽名存證"
      :footer="null"
      width="460px"
      @cancel="signaturePreview = null"
    >
      <template v-if="signaturePreview">
        <div class="sig-meta">
          <div>簽核人：<strong>{{ signaturePreview.responderName }}</strong>{{ signaturePreview.responderTitle ? `（${signaturePreview.responderTitle}）` : '' }}</div>
          <div>簽核時間：{{ formatDateTime(signaturePreview.respondedAt) }} · IP：{{ signaturePreview.responderIp || '—' }}</div>
        </div>
        <div class="sig-frame">
          <img :src="signaturePreview.signatureDataUrl!" alt="客戶手寫簽名" />
        </div>
      </template>
    </a-modal>
  </a-modal>
</template>

<style scoped>
.section-title {
  font-size: 14px;
  font-weight: 600;
  color: #1f1f1f;
  margin-bottom: 10px;
}
.create-panel {
  background: #fafafa;
  border: 1px solid #f0f0f0;
  border-radius: 8px;
  padding: 14px 16px;
}
.create-footer {
  display: flex;
  justify-content: space-between;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px;
}
.hint {
  font-size: 12px;
  color: #8c8c8c;
}
.created-box {
  margin-top: 6px;
}
.link-list {
  display: flex;
  flex-direction: column;
  gap: 10px;
  max-height: 360px;
  overflow-y: auto;
}
.link-card {
  border: 1px solid #f0f0f0;
  border-radius: 8px;
  padding: 12px 14px;
  background: #fff;
}
.link-top {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}
.prefix {
  font-size: 13px;
  background: #f5f5f5;
  padding: 2px 6px;
  border-radius: 4px;
}
.link-meta {
  display: flex;
  flex-wrap: wrap;
  gap: 14px;
  font-size: 12px;
  color: #595959;
  margin-top: 8px;
}
.response-box {
  margin-top: 8px;
  padding: 8px 10px;
  border-radius: 6px;
  font-size: 12px;
}
.response-box.accepted {
  background: #f6ffed;
  border: 1px solid #b7eb8f;
  color: #135200;
}
.response-box.rejected {
  background: #fff2f0;
  border: 1px solid #ffccc7;
  color: #a8071a;
}
.ip-tag {
  margin-left: 8px;
  opacity: 0.75;
}
.resp-note {
  margin-top: 4px;
  white-space: pre-wrap;
}
.sig-meta {
  font-size: 13px;
  color: #595959;
  margin-bottom: 12px;
  line-height: 1.6;
}
.sig-frame {
  border: 1px dashed #d9d9d9;
  border-radius: 8px;
  padding: 12px;
  background: #fff;
  text-align: center;
}
.sig-frame img {
  max-width: 100%;
  max-height: 220px;
}
</style>
