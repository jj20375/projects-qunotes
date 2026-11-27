/**
 * @file quote-share-service.ts
 * 報價單客戶免登入分享連結管理 API（需登入）與客戶公開檢視／簽回 API（免登入）。
 *
 * 安全原則：
 * - 公開門戶呼叫一律使用純 fetch（不帶 JWT、不觸發登入轉址），並將分享權杖置於 POST Body 避免寫入存取日誌。
 * - 公開端點回傳資料嚴格排除任何內部成本與毛利欄位。
 */
import { ApiError, apiRequest } from '@/shared/api/http-client';
import { withBasePath } from '@/shared/utils/base-path';

/** 分享連結目前有效狀態 */
export type QuoteShareLinkStatus = 'active' | 'accepted' | 'rejected' | 'expired' | 'revoked';

/** 單筆報價單分享連結管理資料 */
export interface QuoteShareLinkItem {
  /** 分享連結唯一識別碼 */
  id: string;
  /** 權杖前 8 碼識別前綴 */
  tokenPrefix: string;
  /** 是否設有存取驗證碼 */
  hasPin: boolean;
  /** 是否允許客戶線上簽回或婉拒 */
  allowRespond: boolean;
  /** 連結到期時間（ISO） */
  expiresAt: string;
  /** 手動撤銷時間（ISO） */
  revokedAt: string | null;
  /** 計算後狀態 */
  status: QuoteShareLinkStatus;
  /** 客戶開啟檢視次數 */
  viewCount: number;
  /** 首次檢視時間 */
  firstViewedAt: string | null;
  /** 最後檢視時間 */
  lastViewedAt: string | null;
  /** 最後檢視來源 IP */
  lastViewedIp: string | null;
  /** 客戶回覆結果（accepted / rejected） */
  respondedAction: 'accepted' | 'rejected' | null;
  /** 客戶回覆時間 */
  respondedAt: string | null;
  /** 簽核人姓名 */
  responderName: string | null;
  /** 簽核人職稱 */
  responderTitle: string | null;
  /** 簽回備註或婉拒原因 */
  responderNote: string | null;
  /** 簽核來源 IP */
  responderIp: string | null;
  /** 手寫簽名 PNG Data URL */
  signatureDataUrl: string | null;
  /** 建立者顯示姓名 */
  createdByName: string;
  /** 建立時間 */
  createdAt: string;
}

/** 報價單分享連結列表回應 */
export interface QuoteShareLinkListResponse {
  /** 報價單目前狀態 */
  quoteStatus: string;
  /** 是否允許建立新連結 */
  canCreate: boolean;
  /** 是否允許撤銷連結 */
  canRevoke: boolean;
  /** 分享連結清單 */
  items: QuoteShareLinkItem[];
}

/** 建立報價單分享連結請求參數 */
export interface CreateQuoteShareLinkInput {
  /** 有效天數（1–90，預設 14） */
  expireDays?: number;
  /** 選填存取驗證碼（4–12 碼英數字） */
  pin?: string;
  /** 是否開放線上簽回／婉拒 */
  allowRespond?: boolean;
  /** 若報價目前為已核准，是否同時標記為已送出 */
  markAsSent?: boolean;
}

/** 建立報價單分享連結結果（一次性回傳明文 token） */
export interface CreateQuoteShareLinkResult {
  /** 連結識別碼 */
  id: string;
  /** 一次性明文分享權杖 */
  token: string;
  /** 站內相對路徑（/q?t=...） */
  path: string;
  /** 權杖前 8 碼 */
  tokenPrefix: string;
  /** 是否設有驗證碼 */
  hasPin: boolean;
  /** 是否允許線上簽回 */
  allowRespond: boolean;
  /** 連結到期時間 */
  expiresAt: string;
  /** 是否已自動將報價標記為已送出 */
  autoMarkedSent: boolean;
}

/** 客戶公開檢視報價單之明細列（不含成本欄位） */
export interface PublicQuoteItem {
  sortOrder: number;
  lineType: 'item' | 'section' | 'note';
  itemCode: string | null;
  name: string;
  spec: string | null;
  unit: string | null;
  quantity: number;
  unitPrice: number;
  discountRate: number;
  amount: number;
  remark: string | null;
}

/** 客戶公開檢視報價單主檔（不含成本欄位） */
export interface PublicQuoteData {
  quoteNo: string;
  revisionNo: number;
  status: string;
  isLatest: boolean;
  title: string | null;
  quoteDate: string;
  validUntil: string | null;
  clientName: string;
  clientTaxId: string | null;
  clientAddress: string | null;
  contactName: string | null;
  contactPhone: string | null;
  contactEmail: string | null;
  currency: string;
  discountType: string;
  discountValue: number;
  taxType: string;
  taxIncluded: boolean;
  taxRate: number;
  subtotal: number;
  discountAmount: number;
  netAmount: number;
  taxAmount: number;
  total: number;
  paymentTerms: string | null;
  /** 付款條件分期；金額為後端依報價總價換算的結果 */
  paymentSchedule: { description: string; inputMode: 'percent' | 'amount'; percent: number | null; amount: number; deliveryTerms: string | null }[];
  deliveryTerms: string | null;
  terms: string | null;
  note: string | null;
  items: PublicQuoteItem[];
}

/** 客戶已完成之簽核存證摘要 */
export interface PublicQuoteResponseRecord {
  action: 'accepted' | 'rejected';
  respondedAt: string;
  responderName: string;
  responderTitle: string | null;
  note: string | null;
  signatureDataUrl: string | null;
}

/** 公開檢視報價單端點回應（需要驗證碼時僅回傳基本標頭） */
export type PublicQuoteViewResponse =
  | {
      requiresPin: true;
      companyName: string;
      quoteNo: string;
    }
  | {
      requiresPin: false;
      canRespond: boolean;
      allowRespond: boolean;
      expiresAt: string;
      company: {
        name: string;
        englishName: string | null;
        taxId: string | null;
        phone: string | null;
        address: string | null;
      };
      quote: PublicQuoteData;
      response: PublicQuoteResponseRecord | null;
    };

/** 客戶提交線上簽回或婉拒之請求資料 */
export interface PublicQuoteRespondInput {
  token: string;
  pin?: string;
  action: 'accept' | 'reject';
  responderName: string;
  responderTitle?: string;
  note?: string;
  signatureDataUrl?: string;
}

/**
 * 查詢指定報價單已建立之客戶免登入分享連結清單。
 *
 * @param quoteId 報價單識別碼
 * @returns 分享連結列表與建立／撤銷權限旗標
 */
export function listQuoteShareLinksApi(quoteId: string): Promise<QuoteShareLinkListResponse> {
  return apiRequest<QuoteShareLinkListResponse>(`/api/quotes/${quoteId}/share-links`);
}

/**
 * 為指定報價單建立一條新的客戶分享連結（一次性回傳明文權杖）。
 *
 * @param quoteId 報價單識別碼
 * @param input 有效天數、選填驗證碼與線上簽回設定
 * @returns 新建立連結與一次性明文權杖
 */
export function createQuoteShareLinkApi(quoteId: string, input: CreateQuoteShareLinkInput): Promise<CreateQuoteShareLinkResult> {
  return apiRequest<CreateQuoteShareLinkResult>(`/api/quotes/${quoteId}/share-links`, {
    method: 'POST',
    body: input,
  });
}

/**
 * 撤銷指定報價單分享連結。
 *
 * @param quoteId 報價單識別碼
 * @param linkId 分享連結識別碼
 * @returns 撤銷完成 Promise
 */
export function revokeQuoteShareLinkApi(quoteId: string, linkId: string): Promise<void> {
  return apiRequest<void>(`/api/quotes/${quoteId}/share-links/${linkId}/revoke`, {
    method: 'POST',
  });
}

async function parsePublicError(response: Response): Promise<never> {
  let msg = '無法存取此報價單連結，請聯繫業務窗口。';
  try {
    const body = (await response.json()) as { message?: string };
    if (body?.message) msg = body.message;
  } catch {
    // 保留預設錯誤文案
  }
  throw new ApiError(response.status, msg);
}

/**
 * 客戶免登入取得公開報價單內容（若設驗證碼則回傳 requiresPin: true）。
 *
 * @param token 分享連結權杖
 * @param pin 選填存取驗證碼
 * @returns 公開報價單檢視回應
 */
export async function viewPublicQuoteApi(token: string, pin?: string): Promise<PublicQuoteViewResponse> {
  const response = await fetch(withBasePath('/api/public/quotes/view'), {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ token, pin: pin || undefined }),
  });
  if (!response.ok) await parsePublicError(response);
  return (await response.json()) as PublicQuoteViewResponse;
}

/**
 * 客戶免登入下載官方報價單 PDF 並觸發瀏覽器儲存。
 *
 * @param token 分享連結權杖
 * @param pin 選填存取驗證碼
 * @param fallbackName 無法解析檔名時之預設檔名
 */
export async function downloadPublicQuotePdfApi(token: string, pin?: string, fallbackName = '報價單.pdf'): Promise<void> {
  const response = await fetch(withBasePath('/api/public/quotes/pdf'), {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ token, pin: pin || undefined }),
  });
  if (!response.ok) await parsePublicError(response);

  const disposition = response.headers.get('content-disposition') ?? '';
  const utf8Match = disposition.match(/filename\*=UTF-8''([^;]+)/i);
  const asciiMatch = disposition.match(/filename="?([^";]+)"?/i);
  const fileName = utf8Match ? decodeURIComponent(utf8Match[1]) : asciiMatch ? asciiMatch[1] : fallbackName;

  const blob = await response.blob();
  const url = URL.createObjectURL(blob);
  try {
    const anchor = document.createElement('a');
    anchor.href = url;
    anchor.download = fileName;
    document.body.appendChild(anchor);
    anchor.click();
    anchor.remove();
  } finally {
    URL.revokeObjectURL(url);
  }
}

/**
 * 客戶提交線上簽回接受或婉拒報價。
 *
 * @param input 權杖、驗證碼、動作、簽核人資訊與手寫簽名
 * @returns 更新後之報價狀態與簽核存證
 */
export async function respondPublicQuoteApi(input: PublicQuoteRespondInput): Promise<{ quoteStatus: string; response: PublicQuoteResponseRecord }> {
  const response = await fetch(withBasePath('/api/public/quotes/respond'), {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(input),
  });
  if (!response.ok) await parsePublicError(response);
  return (await response.json()) as { quoteStatus: string; response: PublicQuoteResponseRecord };
}
