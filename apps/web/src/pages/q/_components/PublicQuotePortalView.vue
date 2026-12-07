<script setup lang="ts">
/**
 * @component PublicQuotePortalView
 * 客戶免登入「線上報價檢視與簽回」門戶（/q?t=<token>）：
 * - 獨立於後台 AdminShell，不要求登入，僅顯示公開報價單內容（嚴格不含內部成本與毛利）
 * - 支援選填存取驗證碼解鎖、官方報價單 PDF 下載、手寫簽名板與線上簽回／婉拒
 */
import { computed, reactive, ref } from 'vue';
import zhTW from 'ant-design-vue/es/locale/zh_TW';
import { message, Modal } from 'ant-design-vue';
import DataTable from '@/app/components/DataTable.vue';
import { dataColumns } from '@/shared/table/data-table';
import { ApiError } from '@/shared/api/http-client';
import {
  downloadPublicQuotePdfApi,
  respondPublicQuoteApi,
  viewPublicQuoteApi,
  type PublicQuoteItem,
  type PublicQuoteViewResponse,
} from '@/shared/services/quote-share-service';
import { formatDateTime, formatMoney, quoteStatusColor, quoteStatusLabel } from '@/shared/types/business';
import SignaturePad from './SignaturePad.vue';

const token = new URLSearchParams(window.location.search).get('t')?.trim() ?? '';

const loading = ref(true);
const errorState = ref<{ status: number; message: string } | null>(null);
const viewData = ref<PublicQuoteViewResponse | null>(null);
const pinInput = ref('');
const verifiedPin = ref('');
const unlocking = ref(false);
const downloadingPdf = ref(false);

const respondMode = ref<'accept' | 'reject'>('accept');
const submitting = ref(false);
const respondForm = reactive({
  responderName: '',
  responderTitle: '',
  note: '',
  signatureDataUrl: '',
});

const unlocked = computed(() => (viewData.value && !viewData.value.requiresPin ? viewData.value : null));
const quote = computed(() => unlocked.value?.quote ?? null);
const quoteDisplayNo = computed(() => {
  if (!quote.value) return '';
  return quote.value.revisionNo > 0 ? `${quote.value.quoteNo}-R${quote.value.revisionNo}` : quote.value.quoteNo;
});

const taxTypeLabels: Record<string, string> = {
  taxable: '應稅',
  zero: '零稅率',
  exempt: '免稅',
};

const indexedItems = computed(() => {
  let seq = 0;
  return (quote.value?.items ?? []).map((item, idx) => ({
    ...item,
    _key: `${idx}-${item.sortOrder}`,
    _seq: item.lineType === 'item' ? ++seq : null,
  }));
});

type DisplayQuoteItem = PublicQuoteItem & { _key: string; _seq: number | null };

const col = dataColumns<DisplayQuoteItem>();
const itemColumns = [
  col.display({ id: 'seq', header: '項次', meta: { width: 64, align: 'center' } }),
  col.accessor('name', { header: '品項名稱與規格', meta: { width: 280 } }),
  col.accessor('unit', { header: '單位', meta: { width: 70, align: 'center' } }),
  col.accessor('quantity', { header: '數量', meta: { width: 85, align: 'right' } }),
  col.accessor('unitPrice', { header: '單價', meta: { width: 115, align: 'right' } }),
  col.accessor('discountRate', { header: '折扣', meta: { width: 80, align: 'right' } }),
  col.accessor('amount', { header: '金額', meta: { width: 125, align: 'right' } }),
];

async function load(pin?: string) {
  if (!token) {
    loading.value = false;
    errorState.value = { status: 404, message: '連結缺少報價單權杖，請向業務窗口索取完整連結。' };
    return;
  }
  loading.value = true;
  errorState.value = null;
  try {
    const result = await viewPublicQuoteApi(token, pin);
    viewData.value = result;
    if (!result.requiresPin && pin) {
      verifiedPin.value = pin;
    }
  } catch (error) {
    if (error instanceof ApiError) {
      errorState.value = { status: error.status, message: error.message };
    } else {
      errorState.value = { status: 500, message: (error as Error).message };
    }
  } finally {
    loading.value = false;
  }
}

load();

async function submitPin() {
  if (!pinInput.value.trim()) {
    message.warning('請輸入存取驗證碼');
    return;
  }
  unlocking.value = true;
  try {
    const result = await viewPublicQuoteApi(token, pinInput.value.trim());
    viewData.value = result;
    if (!result.requiresPin) {
      verifiedPin.value = pinInput.value.trim();
    }
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    unlocking.value = false;
  }
}

async function downloadPdf() {
  downloadingPdf.value = true;
  try {
    await downloadPublicQuotePdfApi(token, verifiedPin.value || undefined, `報價單_${quoteDisplayNo.value}.pdf`);
  } catch (error) {
    message.error((error as Error).message);
  } finally {
    downloadingPdf.value = false;
  }
}

function submitRespond() {
  const name = respondForm.responderName.trim();
  const note = respondForm.note.trim();
  if (!name) {
    message.warning('請填寫簽核人姓名');
    return;
  }
  if (respondMode.value === 'reject' && !note) {
    message.warning('婉拒報價時請填寫原因或建議');
    return;
  }

  const isAccept = respondMode.value === 'accept';
  Modal.confirm({
    title: isAccept ? '確認簽回並接受此報價單？' : '確認婉拒此報價單？',
    content: isAccept
      ? `將以「${name}」名義送出正式簽回紀錄，總計 ${quote.value ? `${quote.value.currency} ${formatMoney(quote.value.total)}` : ''}，送出後不可修改。`
      : '送出後將即時通知業務窗口，並記錄您的回覆意見。',
    okText: isAccept ? '確認簽回' : '確認婉拒',
    okType: isAccept ? 'primary' : 'danger',
    cancelText: '取消',
    onOk: async () => {
      submitting.value = true;
      try {
        await respondPublicQuoteApi({
          token,
          pin: verifiedPin.value || undefined,
          action: respondMode.value,
          responderName: name,
          responderTitle: respondForm.responderTitle.trim() || undefined,
          note: note || undefined,
          signatureDataUrl: isAccept && respondForm.signatureDataUrl ? respondForm.signatureDataUrl : undefined,
        });
        message.success(isAccept ? '感謝您的確認，已完成線上簽回！' : '已送出您的回覆意見，感謝回饋。');
        await load(verifiedPin.value || undefined);
      } catch (error) {
        message.error((error as Error).message);
      } finally {
        submitting.value = false;
      }
    },
  });
}
</script>

<template>
  <a-config-provider :locale="zhTW">
    <div class="portal-shell">
      <div class="portal-container">
        <a-card v-if="loading" :bordered="false" class="paper-card">
          <a-skeleton active :paragraph="{ rows: 8 }" />
        </a-card>

        <a-card v-else-if="errorState" :bordered="false" class="paper-card">
          <a-result
            :status="errorState.status === 410 ? 'warning' : '404'"
            :title="errorState.status === 410 ? '報價連結已失效' : '無法開啟報價單'"
            :sub-title="errorState.message"
          />
        </a-card>

        <a-card v-else-if="viewData?.requiresPin" :bordered="false" class="pin-card">
          <div class="pin-company">{{ viewData.companyName }}</div>
          <h2>線上報價單安全驗證</h2>
          <p class="pin-desc">報價單號：<strong>{{ viewData.quoteNo }}</strong><br />請輸入業務窗口提供的存取驗證碼以檢視完整報價內容。</p>
          <a-space direction="vertical" :size="12" style="width: 100%">
            <a-input-password
              v-model:value="pinInput"
              size="large"
              placeholder="請輸入存取驗證碼"
              @press-enter="submitPin"
            />
            <a-button type="primary" size="large" block :loading="unlocking" @click="submitPin">
              驗證並檢視報價單
            </a-button>
          </a-space>
        </a-card>

        <template v-else-if="unlocked && quote">
          <div class="top-bar">
            <div>
              <div class="company-name">{{ unlocked.company.name }}</div>
              <div v-if="unlocked.company.englishName" class="company-en">{{ unlocked.company.englishName }}</div>
              <div class="company-sub">
                <span v-if="unlocked.company.taxId">統編：{{ unlocked.company.taxId }}</span>
                <span v-if="unlocked.company.phone">電話：{{ unlocked.company.phone }}</span>
                <span v-if="unlocked.company.address">{{ unlocked.company.address }}</span>
              </div>
            </div>
            <a-space wrap>
              <a-button type="primary" :loading="downloadingPdf" @click="downloadPdf">下載正式 PDF</a-button>
            </a-space>
          </div>

          <a-card :bordered="false" class="paper-card">
            <div class="quote-head">
              <div>
                <div class="quote-label">報價單 QUOTATION</div>
                <h1 class="quote-no">
                  {{ quoteDisplayNo }}
                  <a-tag class="app-display-tag" :color="quoteStatusColor(quote.status)">{{ quoteStatusLabel(quote.status) }}</a-tag>
                </h1>
                <div v-if="quote.title" class="quote-title">{{ quote.title }}</div>
              </div>
              <div class="quote-dates">
                <div><strong>報價日期：</strong>{{ quote.quoteDate }}</div>
                <div><strong>有效期限：</strong>{{ quote.validUntil ?? '—' }}</div>
                <div class="muted-small">連結效期至 {{ formatDateTime(unlocked.expiresAt) }}</div>
              </div>
            </div>

            <a-divider />

            <a-descriptions title="客戶資料" :column="{ xs: 1, sm: 2, md: 3 }" size="small">
              <a-descriptions-item label="客戶名稱">{{ quote.clientName }}</a-descriptions-item>
              <a-descriptions-item label="統一編號">{{ quote.clientTaxId || '—' }}</a-descriptions-item>
              <a-descriptions-item label="聯絡人">{{ quote.contactName || '—' }}</a-descriptions-item>
              <a-descriptions-item label="聯絡電話">{{ quote.contactPhone || '—' }}</a-descriptions-item>
              <a-descriptions-item label="Email">{{ quote.contactEmail || '—' }}</a-descriptions-item>
              <a-descriptions-item label="地址">{{ quote.clientAddress || '—' }}</a-descriptions-item>
            </a-descriptions>

            <div class="items-section">
              <div class="section-heading">報價明細（幣別：{{ quote.currency }}）</div>
              <DataTable
                :data="indexedItems"
                :columns="itemColumns"
                row-key="_key"
                :scroll-x="760"
                size="small"
                empty-text="無報價品項"
              >
                <template #cell="{ columnId, record }">
                  <template v-if="columnId === 'seq'">
                    <span v-if="record._seq !== null">{{ record._seq }}</span>
                    <a-tag class="app-display-tag" v-else-if="record.lineType === 'section'" color="blue">分節</a-tag>
                    <span v-else class="muted-small">備註</span>
                  </template>
                  <template v-else-if="columnId === 'name'">
                    <strong v-if="record.lineType === 'section'">{{ record.name }}</strong>
                    <template v-else>
                      <div>
                        <span v-if="record.itemCode" class="code-chip">{{ record.itemCode }}</span>
                        {{ record.name }}
                      </div>
                      <div v-if="record.spec" class="spec-line">{{ record.spec }}</div>
                      <div v-if="record.remark" class="remark-line">備註：{{ record.remark }}</div>
                    </template>
                  </template>
                  <template v-else-if="columnId === 'unit'">
                    {{ record.lineType === 'item' ? record.unit || '—' : '' }}
                  </template>
                  <template v-else-if="columnId === 'quantity'">
                    {{ record.lineType === 'item' ? record.quantity : '' }}
                  </template>
                  <template v-else-if="columnId === 'unitPrice'">
                    {{ record.lineType === 'item' ? formatMoney(record.unitPrice) : '' }}
                  </template>
                  <template v-else-if="columnId === 'discountRate'">
                    {{ record.lineType === 'item' && record.discountRate > 0 ? `${record.discountRate}%` : '' }}
                  </template>
                  <template v-else-if="columnId === 'amount'">
                    <strong v-if="record.lineType === 'item'">{{ formatMoney(record.amount) }}</strong>
                  </template>
                </template>
              </DataTable>
            </div>

            <div class="totals-row">
              <dl class="totals-dl">
                <dt>品項總計</dt>
                <dd>{{ formatMoney(quote.subtotal) }}</dd>
                <template v-if="quote.discountAmount > 0">
                  <dt>整單折扣</dt>
                  <dd>-{{ formatMoney(quote.discountAmount) }}</dd>
                </template>
                <dt>未稅總計</dt>
                <dd>{{ formatMoney(quote.netAmount) }}</dd>
                <dt>稅額（{{ taxTypeLabels[quote.taxType] ?? quote.taxType }} {{ quote.taxRate }}%）</dt>
                <dd>{{ formatMoney(quote.taxAmount) }}</dd>
                <dt class="grand">總計（{{ quote.currency }}）</dt>
                <dd class="grand">{{ formatMoney(quote.total) }}</dd>
              </dl>
            </div>

            <a-divider />

            <a-descriptions title="交易條件與條款" :column="{ xs: 1, md: 2 }" size="small">
              <a-descriptions-item label="付款條件">
                <ol v-if="quote.paymentSchedule.length" class="schedule">
                  <li v-for="(row, index) in quote.paymentSchedule" :key="index">
                    {{ row.description }}<template v-if="row.inputMode === 'percent' && row.percent !== null"> {{ row.percent }}%</template>：{{ quote.currency }} {{ formatMoney(row.amount) }}
                    <div v-if="row.deliveryTerms" class="pre-text">交貨：{{ row.deliveryTerms }}</div>
                  </li>
                </ol>
                <div v-else class="pre-text">{{ quote.paymentTerms || '—' }}</div>
              </a-descriptions-item>
              <a-descriptions-item v-if="quote.deliveryTerms" label="交期／交貨條件"><div class="pre-text">{{ quote.deliveryTerms }}</div></a-descriptions-item>
              <a-descriptions-item v-if="quote.terms" label="報價條款" :span="2">
                <div class="pre-text">{{ quote.terms }}</div>
              </a-descriptions-item>
              <a-descriptions-item v-if="quote.note" label="備註" :span="2">
                <div class="pre-text">{{ quote.note }}</div>
              </a-descriptions-item>
            </a-descriptions>
          </a-card>

          <a-card v-if="unlocked.response" :bordered="false" class="paper-card cert-card" :class="unlocked.response.action">
            <div class="cert-title">
              {{ unlocked.response.action === 'accepted' ? '已完成線上簽回確認' : '已提交婉拒與意見回饋' }}
            </div>
            <a-descriptions :column="{ xs: 1, sm: 2 }" size="small" style="margin-top: 12px">
              <a-descriptions-item label="簽核人">{{ unlocked.response.responderName }}</a-descriptions-item>
              <a-descriptions-item label="職稱／單位">{{ unlocked.response.responderTitle || '—' }}</a-descriptions-item>
              <a-descriptions-item label="回覆時間">{{ formatDateTime(unlocked.response.respondedAt) }}</a-descriptions-item>
              <a-descriptions-item label="備註／意見">{{ unlocked.response.note || '—' }}</a-descriptions-item>
            </a-descriptions>
            <div v-if="unlocked.response.signatureDataUrl" class="saved-sig">
              <div class="muted-small">手寫簽名存證：</div>
              <img :src="unlocked.response.signatureDataUrl" alt="簽核人手寫簽名" />
            </div>
          </a-card>

          <a-card v-else-if="unlocked.canRespond" :bordered="false" class="paper-card">
            <div class="respond-head">
              <div>
                <h3 style="margin: 0">線上確認與簽回</h3>
                <div class="muted-small">確認報價內容無誤後，可直接於線上簽回接受，或提出修改建議。</div>
              </div>
              <a-radio-group v-model:value="respondMode" button-style="solid">
                <a-radio-button value="accept">確認接受報價</a-radio-button>
                <a-radio-button value="reject">婉拒／提出意見</a-radio-button>
              </a-radio-group>
            </div>

            <a-form layout="vertical" style="margin-top: 16px">
              <a-row :gutter="12">
                <a-col :xs="24" :sm="12">
                  <a-form-item label="簽核人姓名" required>
                    <a-input v-model:value="respondForm.responderName" :maxlength="100" placeholder="請輸入您的姓名" />
                  </a-form-item>
                </a-col>
                <a-col :xs="24" :sm="12">
                  <a-form-item label="職稱／單位（選填）">
                    <a-input v-model:value="respondForm.responderTitle" :maxlength="100" placeholder="例如：採購經理、專案負責人" />
                  </a-form-item>
                </a-col>
              </a-row>

              <a-form-item :label="respondMode === 'accept' ? '補充備註（選填）' : '婉拒原因或希望調整內容'" :required="respondMode === 'reject'">
                <a-textarea
                  v-model:value="respondForm.note"
                  :rows="3"
                  :maxlength="2000"
                  :placeholder="respondMode === 'accept' ? '例如：請安排下週二進場、或 PO 單號備註' : '請簡述原因或預算／規格調整建議'"
                />
              </a-form-item>

              <a-form-item v-if="respondMode === 'accept'" label="手寫簽名板（選填，送出後將作為簽回存證）">
                <SignaturePad v-model="respondForm.signatureDataUrl" />
              </a-form-item>

              <div class="respond-footer">
                <span class="muted-small">提交時系統將記錄簽核時間與來源 IP 作為雙方確認存證。</span>
                <a-button
                  type="primary"
                  size="large"
                  :danger="respondMode === 'reject'"
                  :loading="submitting"
                  @click="submitRespond"
                >
                  {{ respondMode === 'accept' ? '確認簽回並接受報價' : '送出婉拒與意見' }}
                </a-button>
              </div>
            </a-form>
          </a-card>

          <a-alert
            v-else-if="unlocked.allowRespond"
            type="info"
            show-icon
            message="此報價單目前狀態已鎖定或非最新版本，僅供檢視與下載 PDF；如需確認請聯繫業務窗口。"
          />
        </template>
      </div>
    </div>
  </a-config-provider>
</template>

<style scoped>
.portal-shell {
  min-height: 100vh;
  background: #f3f5f8;
  padding: 24px 16px 48px;
}
.portal-container {
  max-width: 980px;
  margin: 0 auto;
  display: flex;
  flex-direction: column;
  gap: 16px;
}
.top-bar {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 16px;
  flex-wrap: wrap;
}
.company-name {
  font-size: 20px;
  font-weight: 700;
  color: #1f3b5c;
}
.company-en {
  font-size: 13px;
  color: #595959;
}
.company-sub {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  font-size: 12px;
  color: #8c8c8c;
  margin-top: 4px;
}
.paper-card {
  border-radius: 12px;
  box-shadow: 0 2px 12px rgba(15, 23, 42, 0.05);
}
.pin-card {
  max-width: 440px;
  width: 100%;
  margin: 64px auto;
  border-radius: 12px;
  box-shadow: 0 6px 24px rgba(15, 23, 42, 0.08);
  text-align: center;
}
.pin-company {
  font-size: 14px;
  font-weight: 600;
  color: #1677ff;
  margin-bottom: 4px;
}
.pin-desc {
  color: #595959;
  font-size: 13px;
  line-height: 1.6;
  margin-bottom: 18px;
}
.quote-head {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 16px;
  flex-wrap: wrap;
}
.quote-label {
  font-size: 11px;
  letter-spacing: 1.2px;
  color: #8c8c8c;
  font-weight: 600;
}
.quote-no {
  margin: 2px 0 4px;
  font-size: 22px;
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}
.quote-title {
  font-size: 15px;
  color: #434343;
}
.quote-dates {
  text-align: right;
  font-size: 13px;
  line-height: 1.7;
  color: #434343;
}
@media (max-width: 640px) {
  .quote-dates {
    text-align: left;
  }
}
.items-section {
  margin-top: 20px;
}
.section-heading {
  font-size: 14px;
  font-weight: 600;
  color: #1f1f1f;
  margin-bottom: 10px;
}
.code-chip {
  display: inline-block;
  font-size: 11px;
  color: #595959;
  background: #f5f5f5;
  padding: 1px 6px;
  border-radius: 4px;
  margin-right: 6px;
}
.spec-line {
  font-size: 12px;
  color: #595959;
  white-space: pre-wrap;
  margin-top: 2px;
}
.remark-line {
  font-size: 12px;
  color: #8c8c8c;
  margin-top: 2px;
}
.totals-row {
  display: flex;
  justify-content: flex-end;
  margin-top: 16px;
}
.totals-dl {
  display: grid;
  grid-template-columns: auto minmax(130px, auto);
  gap: 6px 24px;
  margin: 0;
  font-variant-numeric: tabular-nums;
}
.totals-dl dt {
  color: #595959;
  text-align: right;
}
.totals-dl dd {
  margin: 0;
  text-align: right;
}
.totals-dl .grand {
  font-size: 18px;
  font-weight: 700;
  color: #1f4e79;
  padding-top: 4px;
  border-top: 1px solid #f0f0f0;
}
.pre-text {
  white-space: pre-wrap;
  line-height: 1.6;
}
.schedule {
  margin: 0;
  padding-left: 1.6em;
  line-height: 1.6;
}
.cert-card.accepted {
  border-left: 4px solid #52c41a;
  background: #fcfff9;
}
.cert-card.rejected {
  border-left: 4px solid #ff4d4f;
  background: #fffafa;
}
.cert-title {
  font-size: 16px;
  font-weight: 700;
  color: #1f1f1f;
}
.saved-sig {
  margin-top: 12px;
}
.saved-sig img {
  margin-top: 6px;
  max-width: 320px;
  max-height: 140px;
  border: 1px solid #f0f0f0;
  border-radius: 6px;
  background: #fff;
  padding: 6px;
}
.respond-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}
.respond-footer {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
  margin-top: 8px;
}
.muted-small {
  font-size: 12px;
  color: #8c8c8c;
}
</style>
